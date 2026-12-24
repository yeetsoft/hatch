import { useCallback, useEffect, useRef, useState } from 'react';
import {
  approveLadderProposal,
  getLadderProposals,
  getProjectLadder,
  putProjectLadder,
  rejectLadderProposal,
} from '../api/client';
import { message } from './errors';
import { isStale, ladderClears, ladderDirty, ladderFaults } from './ladderEditor';
import type { LadderProposal, ProjectLadder } from '../types';

/** What the section draws, and the calls it makes. `useLadderEditor` builds it; a test builds one by hand. */
export interface LadderEditor {
  /** The ladder as last read, or null until it has been. */
  ladder: ProjectLadder | null;
  /** Why the ladder could not be read, or null. */
  loadError: string | null;
  /** What the box holds. */
  text: string;
  setText: (text: string) => void;
  /** Each refusal of the last write, one to a line. */
  faults: string[];
  /** Whether the last write was refused as made from an old version. */
  stale: boolean;
  /** The proposals waiting on an owner, oldest first, or null until read. */
  proposals: LadderProposal[] | null;
  /** What each proposal was refused with, by its id. */
  refusals: Record<number, string[]>;
  /** The proposal being decided now, or null. */
  deciding: number | null;
  /** Whether a clear is being written. */
  clearing: boolean;
  reload: () => void;
  clear: () => void;
  approve: (proposalId: number) => void;
  reject: (proposalId: number) => void;
}

/**
 * The ladder's state for one project: the box, the version it was read at,
 * and the proposals waiting. `projectId` null holds nothing (no project is
 * open, or it is a list, which has no ladder). The dialog's own Save calls
 * `save()` first, so a refused ladder writes nothing else.
 */
export function useLadderEditor(projectId: number | null): LadderEditor & { save: () => Promise<boolean> } {
  const [ladder, setLadder] = useState<ProjectLadder | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [text, setText] = useState('');
  const [faults, setFaults] = useState<string[]>([]);
  const [stale, setStale] = useState(false);
  const [proposals, setProposals] = useState<LadderProposal[] | null>(null);
  const [refusals, setRefusals] = useState<Record<number, string[]>>({});
  const [deciding, setDeciding] = useState<number | null>(null);
  const [clearing, setClearing] = useState(false);
  // An answer for a project or a read that has since been replaced is dropped whole.
  const generation = useRef(0);

  // A different project, or none, starts from nothing: the same reset the dialog does for its own draft.
  const [forId, setForId] = useState<number | null>(null);
  if (forId !== projectId) {
    setForId(projectId);
    setLadder(null);
    setProposals(null);
    setText('');
    setLoadError(null);
    setFaults([]);
    setStale(false);
    setRefusals({});
    setDeciding(null);
  }

  const load = useCallback(async () => {
    const mine = ++generation.current;
    if (projectId === null) return;
    try {
      const [read, waiting] = await Promise.all([getProjectLadder(projectId), getLadderProposals(projectId)]);
      if (mine !== generation.current) return;
      setLadder(read);
      setText(read.yaml);
      setProposals(waiting);
      setLoadError(null);
      setFaults([]);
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

  // Reads on open. A newer read, or leaving the project, makes an older one stale: load() takes the next number.
  useEffect(() => {
    void load();
  }, [load]);

  /** Writes `yaml` as the ladder. True where it was taken. */
  async function write(yaml: string): Promise<boolean> {
    if (projectId === null || ladder === null) return true;
    setFaults([]);
    setStale(false);
    try {
      const next = await putProjectLadder(projectId, yaml, ladder.version);
      setLadder(next);
      setText(next.yaml);
      void loadProposals();
      return true;
    } catch (err) {
      if (isStale(err)) setStale(true);
      else setFaults(ladderFaults(err));
      return false;
    }
  }

  async function save(): Promise<boolean> {
    if (ladder === null || !ladderDirty(text, ladder)) return true;
    if (ladderClears(text, ladder)) {
      setFaults(['The box is empty. Press Clear the ladder to clear it, or put the ladder back.']);
      return false;
    }
    return write(text);
  }

  async function clear() {
    setClearing(true);
    try {
      await write('');
    } finally {
      setClearing(false);
    }
  }

  async function decide(proposalId: number, approves: boolean) {
    const call = approves ? approveLadderProposal : rejectLadderProposal;
    if (projectId === null) return;
    setDeciding(proposalId);
    setRefusals((r) => {
      const rest = { ...r };
      delete rest[proposalId];
      return rest;
    });
    try {
      await call(projectId, proposalId);
      // An approval changed the ladder, so the box takes the new one. A rejection changed only the list, and
      // leaves whatever is typed in the box alone.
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
    text,
    setText,
    faults,
    stale,
    proposals,
    refusals,
    deciding,
    clearing,
    reload: () => void load(),
    clear: () => void clear(),
    approve: (proposalId) => void decide(proposalId, true),
    reject: (proposalId) => void decide(proposalId, false),
    save,
  };
}

