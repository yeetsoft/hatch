import { useCallback, useEffect, useRef, useState } from 'react';
import {
  approveLadderProposal,
  getLadderProposals,
  getProjectLadder,
  putProjectLadder,
  putProjectLadderFields,
  rejectLadderProposal,
} from '../api/client';
import { message } from './errors';
import { isStale, ladderFaults } from './ladderEditor';
import {
  bodyFor,
  draftOf,
  routeFaults,
  stageDraftOf,
  stagesBodyFor,
  type LevelDraft,
  type RoutedFaults,
} from './ladderScreen';
import type { LadderProposal, ProjectLadder } from '../types';

const NO_FAULTS: RoutedFaults = { byLevel: {}, byStage: {}, other: [] };

/** What the project ladder screen draws, and the calls it makes. `useProjectLadder` builds it; a test builds one by hand. */
export interface ProjectLadderState {
  /** The ladder as last read, or null until it has been. */
  ladder: ProjectLadder | null;
  /** Why the ladder could not be read, or null. */
  loadError: string | null;
  /** The level as its form holds it: what the owner typed, else the ladder's own. */
  draftFor: (level: number) => LevelDraft;
  /** Whether the owner has typed in a level and not saved it. */
  touched: (level: number) => boolean;
  setDraft: (level: number, draft: LevelDraft) => void;
  /** The four stage names as their boxes hold them, by stage id. */
  stageNames: Record<string, string>;
  stageTouched: (stage: string) => boolean;
  setStageName: (stage: string, name: string) => void;
  /** The last refusal, each sentence put on the level or stage it names. */
  faults: RoutedFaults;
  /** Whether the last write was refused as made from an old version. */
  stale: boolean;
  /** What is being written now: `level 3`, `stage beta` or `clear`, else null. */
  saving: string | null;
  /** The proposals waiting on an owner, oldest first, or null until read. */
  proposals: LadderProposal[] | null;
  /** What each proposal was refused with, by its id. */
  refusals: Record<number, string[]>;
  /** The proposal being decided now, or null. */
  deciding: number | null;
  reload: () => void;
  saveLevel: (level: number) => void;
  /** Saves one stage's name; the others go back as the server holds them. */
  saveStage: (stage: string) => void;
  clear: () => void;
  approve: (proposalId: number) => void;
  reject: (proposalId: number) => void;
}

/**
 * The ladder's state for one project: the version it was read at, a draft for each level an owner has typed
 * in, and the proposals waiting. A save sends the server's current ladder with only that level, or only the
 * stage names, replaced, so one level is edited without the rest. What is typed in other levels is kept
 * across a save, a refusal and an approval; only the saved level's draft is let go.
 */
export function useProjectLadder(projectId: number | null): ProjectLadderState {
  const [ladder, setLadder] = useState<ProjectLadder | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [drafts, setDrafts] = useState<Record<number, LevelDraft>>({});
  const [stageDrafts, setStageDrafts] = useState<Record<string, string>>({});
  const [faults, setFaults] = useState<RoutedFaults>(NO_FAULTS);
  const [stale, setStale] = useState(false);
  const [saving, setSaving] = useState<string | null>(null);
  const [proposals, setProposals] = useState<LadderProposal[] | null>(null);
  const [refusals, setRefusals] = useState<Record<number, string[]>>({});
  const [deciding, setDeciding] = useState<number | null>(null);
  // An answer for a project or a read that has since been replaced is dropped whole.
  const generation = useRef(0);

  // A different project starts from nothing.
  const [forId, setForId] = useState<number | null>(null);
  if (forId !== projectId) {
    setForId(projectId);
    setLadder(null);
    setProposals(null);
    setDrafts({});
    setStageDrafts({});
    setLoadError(null);
    setFaults(NO_FAULTS);
    setStale(false);
    setRefusals({});
    setDeciding(null);
    setSaving(null);
  }

  const load = useCallback(async () => {
    const mine = ++generation.current;
    if (projectId === null) return;
    try {
      const [read, waiting] = await Promise.all([getProjectLadder(projectId), getLadderProposals(projectId)]);
      if (mine !== generation.current) return;
      setLadder(read);
      setProposals(waiting);
      setLoadError(null);
      setFaults(NO_FAULTS);
      setStale(false);
      setRefusals({});
    } catch (err) {
      if (mine === generation.current) setLoadError(message(err));
    }
  }, [projectId]);

  const loadProposals = useCallback(async () => {
    if (projectId === null) return;
    const mine = generation.current;
    try {
      const waiting = await getLadderProposals(projectId);
      if (mine === generation.current) setProposals(waiting);
    } catch {
      // The list stays as it was; the next open reads it again.
    }
  }, [projectId]);

  useEffect(() => {
    void load();
  }, [load]);

  /** Runs a write; true where it was taken. A refusal is put where it was caused, and nothing typed is lost. */
  async function write(what: string, send: (read: ProjectLadder) => Promise<ProjectLadder>): Promise<boolean> {
    if (projectId === null || ladder === null) return false;
    setSaving(what);
    setFaults(NO_FAULTS);
    setStale(false);
    try {
      const next = await send(ladder);
      setLadder(next);
      void loadProposals();
      return true;
    } catch (err) {
      if (isStale(err)) setStale(true);
      else setFaults(routeFaults(ladderFaults(err)));
      return false;
    } finally {
      setSaving(null);
    }
  }

  async function saveLevel(level: number) {
    const draft = drafts[level];
    if (projectId === null || ladder === null || draft === undefined) return;
    const body = bodyFor(ladder, level, draft);
    const done = await write(`level ${level}`, (read) =>
      putProjectLadderFields(projectId, read.version, body.stages, body.levels),
    );
    if (done) {
      setDrafts((d) => {
        const rest = { ...d };
        delete rest[level];
        return rest;
      });
    }
  }

  async function saveStage(stage: string) {
    if (projectId === null || ladder === null || stageDrafts[stage] === undefined) return;
    const body = stagesBodyFor(ladder, { ...stageDraftOf(ladder), [stage]: stageDrafts[stage] });
    const done = await write(`stage ${stage}`, (read) =>
      putProjectLadderFields(projectId, read.version, body.stages, body.levels),
    );
    if (done) {
      setStageDrafts((d) => {
        const rest = { ...d };
        delete rest[stage];
        return rest;
      });
    }
  }

  async function clear() {
    if (projectId === null) return;
    await write('clear', (read) => putProjectLadder(projectId, '', read.version));
  }

  async function decide(proposalId: number, approves: boolean) {
    if (projectId === null) return;
    const call = approves ? approveLadderProposal : rejectLadderProposal;
    setDeciding(proposalId);
    setRefusals((r) => {
      const rest = { ...r };
      delete rest[proposalId];
      return rest;
    });
    try {
      await call(projectId, proposalId);
      // An approval changed the ladder, so it is read again; what is typed stays. A rejection changed only the list.
      if (approves) await load();
      else await loadProposals();
    } catch (err) {
      setRefusals((r) => ({ ...r, [proposalId]: ladderFaults(err) }));
      void loadProposals();
    } finally {
      setDeciding(null);
    }
  }

  return {
    ladder,
    loadError,
    draftFor: (level) => drafts[level] ?? draftOf(ladder?.levels[String(level)]),
    touched: (level) => drafts[level] !== undefined,
    setDraft: (level, draft) => setDrafts((d) => ({ ...d, [level]: draft })),
    stageNames: { ...(ladder ? stageDraftOf(ladder) : {}), ...stageDrafts },
    stageTouched: (stage) => stageDrafts[stage] !== undefined,
    setStageName: (stage, name) => setStageDrafts((d) => ({ ...d, [stage]: name })),
    faults,
    stale,
    saving,
    proposals,
    refusals,
    deciding,
    reload: () => void load(),
    saveLevel: (level) => void saveLevel(level),
    saveStage: (stage) => void saveStage(stage),
    clear: () => void clear(),
    approve: (proposalId) => void decide(proposalId, true),
    reject: (proposalId) => void decide(proposalId, false),
  };
}
