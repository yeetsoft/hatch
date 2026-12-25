/* The Steer side of the Readiness page: every area of the projects in scope as one row each, narrowed and ordered as
   the address says and read a page at a time as the reader nears the end. The words are lib/readinessSteer's and
   lib/steerView's.

   Every row draws its indent and its name link at once, so Tab and a screen reader reach every row; the rest of a row is
   drawn once it comes near, over a height held for it. */

import { Fragment, memo, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { MouseEvent, ReactNode } from 'react';
import { Button, EmptyState, PageHeader, ProjectMark } from '@hatch/ui';
import { Link, useLocation, useNavigate, useSearchParams } from 'react-router-dom';
import { getReadinessAreas, getReadinessViews } from '../api/client';
import { AmbitionViewSwitch } from './AmbitionViewSwitch';
import { AreaBulkOutcome, AreaBulkToolbar, RefusedBatchOutcome } from './AreaBulkToolbar';
import { OnePitch, PitchFlow } from './PitchFlow';
import { ProposalRows, ProposalsHead } from './SteerProposals';
import { applyGoal, applyShape, applyVerdict, applyWait, keptAfter, projectIdOf } from '../lib/areaBulk';
import type { AreaBulkResult, BulkForm } from '../lib/areaBulk';
import {
  EVERY_MATCH_PAGE,
  cappedWords,
  capFor,
  clear,
  isSelectable,
  rowKey,
  selectEveryMatch,
  selectLoaded,
  selectionKind,
  toggleOne,
  toggleRun,
} from '../lib/areaSelection';
import { SteerBar } from './SteerBar';
import { message } from '../lib/errors';
import { mayShape } from '../lib/readinessShaping';
import { areaPath, pitchEmptyWords } from '../lib/pitches';
import type { VerdictOutcome } from '../lib/pitches';
import {
  isProposalsView,
  openPitchId,
  othersOf,
  paneShown,
  proposalsPressWords,
  refusedBatch,
  withPane,
  withPitch,
  withoutProposalKeys,
} from '../lib/steerProposals';
import type { ProposalsPane, RefusedBatch } from '../lib/steerProposals';
import { projectLogoUrl } from '../lib/projectLogo';
import {
  HEADING_WORDS,
  NO_AREA_WORDS,
  WAITS_WORDS,
  appendPage,
  climbWords,
  costWords,
  draftWords,
  goalWords,
  hasMore,
  levelWords,
  mergeProjects,
  moreWords,
  movedWords,
  numberWords,
  productPath,
  shapingWords,
  startWords,
} from '../lib/readinessSteer';
import type { ReadinessMode, SteerList } from '../lib/readinessSteer';
import { nextLevelsPath } from '../lib/productPage';
import { scopeSearch } from '../lib/scope';
import {
  MOST_PAGES,
  NO_USE_WORDS,
  clearNarrowing,
  emptyWords,
  headsShown,
  namesSteer,
  narrowed,
  needsUsed,
  pagesWanted,
  readView,
  treeShown,
  usedDefault,
  usedNames,
  viewQuery,
  writeView,
} from '../lib/steerView';
import type { SteerView } from '../lib/steerView';
import { openingAddress, resolveOpening } from '../lib/steerViews';
import { useMe } from '../lib/useMe';
import { useNearViewport } from '../lib/useNearViewport';
import { useScope } from '../lib/useScope';
import { usePhone } from '../lib/viewport';
import type {
  Project,
  ReadinessAreaProject,
  ReadinessAreaRow,
  ReadinessNumber,
  SavedReadinessViews,
} from '../types';

/** The most rows one page holds, which the server also caps at. */
const PAGE = EVERY_MATCH_PAGE;

/** How long what a yes filed, an epic or an area, stays above the list. */
const FILED_NOTICE_MS = 6000;

/** No project's rows left out: one array, so the list's read is not remade on each draw. */
const EVERY_ROW: string[] = [];

export function ReadinessSteer({
  onView,
  opened,
  onOpened,
}: {
  onView: (mode: ReadinessMode) => void;
  /** This visit has already had its opening view, or an address that stood in for one. */
  opened: boolean;
  onOpened: () => void;
}) {
  const scope = useScope();
  const scopeKey = scope.isScoped ? scope.keys.join(',') : '';
  const [params] = useSearchParams();
  const { pathname } = useLocation();
  const navigate = useNavigate();
  const search = params.toString();
  const view = useMemo(() => readView(new URLSearchParams(search)), [search]);
  const query = viewQuery(view);

  /* A person's views are read for a person alone: the routes refuse anybody else. */
  const { me, settled } = useMe();
  const keeps = mayShape(me);
  const [saved, setSaved] = useState<SavedReadinessViews | null>(null);
  const [unread, setUnread] = useState(false);
  useEffect(() => {
    if (!keeps) return;
    let live = true;
    getReadinessViews().then(
      (fresh) => {
        if (live) setSaved(fresh);
      },
      () => {
        if (live) setUnread(true);
      },
    );
    return () => {
      live = false;
    };
  }, [keeps]);

  const [names, setNames] = useState<string[]>([]);
  const seen = useCallback((rows: ReadinessAreaRow[]) => setNames((held) => usedNames(rows, held)), []);

  const write = (next: SteerView, pages = 1) => {
    /* A new view starts with no pitch open and on its own first pane; reading more of this one keeps both. */
    const base = viewQuery(next) === query ? params : withoutProposalKeys(params);
    const to = scopeSearch(writeView(base, next, pages));
    if (to !== scopeSearch(params)) navigate({ pathname, search: to }, { replace: true });
  };

  /* A bare address reads no list until it is known whether the person opens at a view of theirs. */
  const named = namesSteer(params);
  const answered = settled && (!keeps || saved !== null || unread);
  const waiting = !opened && !named;
  useEffect(() => {
    if (opened) return;
    if (!named) {
      if (!answered) return;
      const wanted = resolveOpening(saved?.opens, saved?.views ?? []);
      const next = wanted && openingAddress(params, wanted);
      if (next) {
        /* The address now names the view, so the next pass marks the visit opened. */
        navigate({ pathname, search: scopeSearch(next) }, { replace: true });
        return;
      }
    }
    onOpened();
  }, [opened, named, answered, saved, params, pathname, navigate, onOpened]);

  const projectId = scope.isScoped && scope.ids.length === 1 ? scope.ids[0] : undefined;
  const keys = scope.isScoped && scope.ids.length > 1 ? scope.keys : EVERY_ROW;
  const clear = () => write(clearNarrowing(view));
  /* Keyed on the scope and the view, so a change of either starts the list again. */
  const listKey = `${scopeKey}|${query}`;

  let list: ReactNode;
  if (waiting) {
    list = <p className="text-muted">Loading…</p>;
  } else if (needsUsed(view)) {
    list = (
      <PickUse
        key={listKey}
        projectId={projectId}
        keys={keys}
        onPick={(used) => write({ ...view, used }, pagesWanted(params))}
        onClear={clear}
        onSeen={seen}
      />
    );
  } else {
    list = (
      <SteerList
        key={listKey}
        projectId={projectId}
        keys={keys}
        view={view}
        pages={pagesWanted(params)}
        onPages={(pages) => write(view, pages)}
        onClear={clear}
        onOpenProposals={() => write({ ...clearNarrowing(view), filters: ['has-proposal'] })}
        onSeen={seen}
        headed={scope.projects.length > 1}
        marks={scope.allProjects}
      />
    );
  }

  return (
    <div className="hatch-page hatch-readiness-page">
      <PageHeader
        title="Portfolio"
        switcher={<AmbitionViewSwitch mode="steer" onView={onView} />}
        description="Every area of the projects in scope, its level, its climb, its cost and what waits on a person."
      />
      {scope.loaded ? (
        <>
          <SteerBar view={view} names={names} saved={keeps ? saved : null} onView={(next) => write(next)} onSaved={setSaved} />
          {list}
        </>
      ) : (
        <p className="text-muted">Loading…</p>
      )}
    </div>
  );
}

/** Much used at rest with no number named: the read refuses that, so the plain first page is read to name one. */
function PickUse({
  projectId,
  keys,
  onPick,
  onClear,
  onSeen,
}: {
  projectId: number | undefined;
  keys: string[];
  onPick: (used: string) => void;
  onClear: () => void;
  onSeen: (rows: ReadinessAreaRow[]) => void;
}) {
  const [none, setNone] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [attempt, setAttempt] = useState(0);
  const pick = useRef(onPick);
  useEffect(() => {
    pick.current = onPick;
  });

  useEffect(() => {
    let live = true;
    getReadinessAreas(projectId, 0, PAGE).then(
      (page) => {
        if (!live) return;
        const { rows } = appendPage(null, page, keys);
        onSeen(rows);
        const used = usedDefault(rows);
        if (used === null) setNone(true);
        else pick.current(used);
      },
      (err: unknown) => {
        if (live) setError(message(err));
      },
    );
    return () => {
      live = false;
    };
  }, [projectId, keys, attempt, onSeen]);

  if (error !== null) {
    return (
      <div className="hatch-readiness-failed" role="alert">
        <p className="text-danger">Readiness could not be read: {error}</p>
        <Button
          onClick={() => {
            setError(null);
            setAttempt((n) => n + 1);
          }}
        >
          Try again
        </Button>
      </div>
    );
  }

  if (none) return <EmptyState message={NO_USE_WORDS} action={<Button onClick={onClear}>Clear</Button>} />;

  return <p className="text-muted">Loading…</p>;
}

function SteerList({
  projectId,
  keys,
  view,
  pages,
  onPages,
  onClear,
  onOpenProposals,
  onSeen,
  headed,
  marks,
}: {
  /** The one project to ask for, or none to read every project in the caller's scope. */
  projectId: number | undefined;
  /** The keys to keep the rows of, where several projects are picked; empty to keep every row. */
  keys: string[];
  /** The narrowing and the order. */
  view: SteerView;
  /** The pages the address names. */
  pages: number;
  /** Writes how many pages have been read into the address. */
  onPages: (pages: number) => void;
  onClear: () => void;
  /** Turns the list to its Proposals view. */
  onOpenProposals: () => void;
  onSeen: (rows: ReadinessAreaRow[]) => void;
  /** Several projects are shown. */
  headed: boolean;
  marks: Project[];
}) {
  const navigate = useNavigate();
  const phone = usePhone();
  const [params] = useSearchParams();
  const { me } = useMe();
  const person = mayShape(me);
  const [list, setList] = useState<SteerList | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [now] = useState(() => new Date());
  /* What the link asked for, read one page after another. */
  const [target] = useState(pages);
  const busy = useRef(false);
  /* Counted up by each read of the list from its start, so a page still in flight for the one before is dropped. */
  const generation = useRef(0);
  const offset = list?.received ?? 0;
  const query = viewQuery(view);

  /* The ticked rows, by `kind:id`. `held` keeps the rows and projects of ticks the list does not hold now: those read
     by Select every match, and those a write refused, which stay ticked across the list being read again. */
  const [selected, setSelected] = useState<ReadonlySet<string>>(() => clear());
  const [held, setHeld] = useState<{ rows: Map<string, ReadinessAreaRow>; projects: ReadinessAreaProject[] }>(() => ({
    rows: new Map(),
    projects: [],
  }));
  const [reading, setReading] = useState(false);
  const [working, setWorking] = useState(false);
  const [note, setNote] = useState<string | null>(null);
  const [outcome, setOutcome] = useState<AreaBulkResult | null>(null);
  const [refusal, setRefusal] = useState<RefusedBatch | null>(null);
  const lastTicked = useRef<string | null>(null);

  /* What the last deciding call on one pitch filed. */
  const [filed, setFiled] = useState<Pick<VerdictOutcome, 'filed' | 'area'> | null>(null);
  const filedTimer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  useEffect(() => () => clearTimeout(filedTimer.current), []);

  const next = useCallback(() => {
    if (busy.current) return;
    busy.current = true;
    setError(null);
    const mine = generation.current;
    getReadinessAreas(projectId, offset, PAGE, query)
      .then(
        (page) => {
          if (mine !== generation.current) return;
          setList((was) => appendPage(was, page, keys));
          onSeen(page.rows);
        },
        (err: unknown) => {
          if (mine === generation.current) setError(message(err));
        },
      )
      .finally(() => {
        if (mine === generation.current) busy.current = false;
      });
  }, [projectId, offset, keys, query, onSeen]);

  const pagesRead = useRef(0);
  useEffect(() => {
    pagesRead.current = list?.pages ?? 0;
  }, [list]);

  /** Reads the list again from its start, as far as it had been read, keeping what is on screen until it is back. So
      the rows at its foot stay where they were. */
  const reread = useCallback(async () => {
    const mine = ++generation.current;
    busy.current = true;
    try {
      let fresh: SteerList | null = null;
      do {
        const page = await getReadinessAreas(projectId, fresh?.received ?? 0, PAGE, query);
        if (mine !== generation.current) return;
        fresh = appendPage(fresh, page, keys);
      } while (!fresh.done && fresh.pages < pagesRead.current);
      setList(fresh);
    } catch (err) {
      if (mine === generation.current) setError(message(err));
    } finally {
      if (mine === generation.current) busy.current = false;
    }
  }, [projectId, keys, query]);

  /* The first pages are asked for at once, and each later one when the press after the rows comes near. A page that
     failed waits for the press. */
  const [more, setMore] = useState<HTMLDivElement | null>(null);
  const near = useNearViewport(more, String(offset));
  const wanted = list === null || (!list.done && (list.pages < target || near));
  useEffect(() => {
    if (wanted && error === null) next();
  }, [wanted, error, next]);

  /* Written as each page arrives, once the pages the link asked for are in. A list that has gone writes nothing. */
  const read = list?.pages ?? 0;
  const done = list?.done ?? false;
  const writePages = useRef(onPages);
  const addressed = useRef(pages);
  useEffect(() => {
    writePages.current = onPages;
    addressed.current = pages;
  });
  useEffect(() => {
    if (read === 0 || (!done && read < target)) return;
    const count = Math.min(read, MOST_PAGES);
    if (count !== addressed.current) writePages.current(count);
  }, [read, done, target]);

  const navigateRef = useRef(navigate);
  useEffect(() => {
    navigateRef.current = navigate;
  });
  const open = useCallback((id: number) => navigateRef.current(productPath(id)), []);

  const rowsByKey = useMemo(() => {
    const byKey = new Map(held.rows);
    for (const row of list?.rows ?? []) byKey.set(rowKey(row), row);
    for (const row of list?.proposals ?? []) byKey.set(rowKey(row), row);
    return byKey;
  }, [list, held.rows]);
  const projects = useMemo(() => mergeProjects(held.projects, list?.projects), [held.projects, list]);
  const nameOf = useCallback((projectKey: string) => marks.find((m) => m.key === projectKey)?.name ?? projectKey, [marks]);
  const proposalsView = isProposalsView(view);
  const pane: ProposalsPane = proposalsView ? paneShown(params, phone) : 'rows';
  /* Under the Proposals view the rows are one of its panes; elsewhere they follow the last area page. */
  const proposalRows = useMemo(
    () => (list && pane === 'rows' && (proposalsView || list.done) ? list.proposals : []),
    [list, pane, proposalsView],
  );
  const areaKeys = useMemo(() => (list?.rows ?? []).filter(isSelectable).map(rowKey), [list]);
  /* The rows a tick can be put on, in the order drawn: what a Shift-click runs over. */
  const drawnKeys = useMemo(() => [...areaKeys, ...proposalRows.map(rowKey)], [areaKeys, proposalRows]);
  const loadedKeys = areaKeys.length > 0 ? areaKeys : drawnKeys;
  const kind = selectionKind(selected, rowsByKey);

  const openId = openPitchId(params);
  const openRow = openId !== null && proposalRows.some((row) => row.id === openId);

  /* The address as it stands when a call lands, which may be later than the press that sent it. */
  const addressNow = useRef(params);
  useEffect(() => {
    addressNow.current = params;
  });
  const go = useCallback((next: (now: URLSearchParams) => URLSearchParams) => {
    const to = scopeSearch(next(addressNow.current));
    navigateRef.current({ search: to }, { replace: true });
  }, []);
  const openPitch = useCallback((id: number | null) => go((now) => withPitch(now, id)), [go]);
  const showPane = useCallback((to: ProposalsPane) => go((now) => withPane(now, to, phone)), [go, phone]);

  /** A call landed on one pitch. */
  const decided = useCallback(
    (result: VerdictOutcome) => {
      setNote(null);
      clearTimeout(filedTimer.current);
      const made = result.filed || result.area ? result : null;
      setFiled(made);
      if (made) filedTimer.current = setTimeout(() => setFiled(null), FILED_NOTICE_MS);
      if (result.stillWaiting) return;

      /* A ticked key with no row reads as an area, which would leave the selection mixed. */
      const key = rowKey({ kind: 'proposal', id: result.pitch.id });
      setSelected((was) => (was.has(key) ? toggleOne(was, key) : was));
      void reread();
    },
    [reread],
  );
  /** A call on the open pitch, which closes it where it no longer waits. */
  const decidedOpen = useCallback(
    (result: VerdictOutcome) => {
      decided(result);
      if (!result.stillWaiting) openPitch(null);
    },
    [decided, openPitch],
  );

  /* The ticks are the shared state; a row asks to change one, and a shift-click asks for the run since the last. */
  const tick = useCallback(
    (key: string, shift: boolean) => {
      setNote(null);
      /* Read now: the updater below runs after `lastTicked` is moved on to this row. */
      const from = lastTicked.current;
      setSelected((was) => (shift && from !== null ? toggleRun(was, drawnKeys, from, key) : toggleOne(was, key)));
      lastTicked.current = key;
    },
    [drawnKeys],
  );

  const clearAll = () => {
    setSelected(clear());
    setNote(null);
    setRefusal(null);
    lastTicked.current = null;
  };

  const everyMatch = async () => {
    if (list === null) return;
    setReading(true);
    setNote(null);
    try {
      const every = await selectEveryMatch({ projectId, keys, query }, capFor('area'));
      setHeld((was) => {
        const rows = new Map(was.rows);
        for (const row of every.rows) rows.set(rowKey(row), row);
        return { rows, projects: mergeProjects(was.projects, every.projects) };
      });
      setSelected((was) => selectLoaded(was, every.rows.map(rowKey)));
      if (every.capped) setNote(cappedWords(capFor('area')));
    } catch (err) {
      setNote(`Every match could not be read: ${message(err)}`);
    } finally {
      setReading(false);
    }
  };

  const write = async (form: BulkForm) => {
    const ticked = [...selected].map((key) => rowsByKey.get(key)).filter((r): r is ReadinessAreaRow => r !== undefined);
    const idOf = projectIdOf(projects);

    setWorking(true);
    setOutcome(null);
    setRefusal(null);
    let result: AreaBulkResult;
    if (form.action === 'goal') {
      result = await applyGoal(
        ticked.map((r) => r.id),
        form.level === 'clear' || form.level === null ? null : form.level,
        form.by === '' ? null : form.by,
      );
    } else if (form.action === 'wait') result = await applyWait(ticked, idOf);
    else if (form.action === 'shape') result = await applyShape(ticked, idOf);
    else result = await applyVerdict(ticked, form.call ?? 'no');

    /* A refused row stays ticked, and its row is kept for when the list is read again. */
    const kept = keptAfter(selected, result);
    setSelected(kept);
    setHeld((was) => {
      const rows = new Map<string, ReadinessAreaRow>();
      for (const key of kept) {
        const row = rowsByKey.get(key) ?? was.rows.get(key);
        if (row) rows.set(key, row);
      }
      return { rows, projects };
    });
    const refused = form.action === 'decide' ? refusedBatch(result.wholeFailure, ticked, form.call ?? 'no') : null;
    setRefusal(refused);
    setOutcome(refused ? null : result);
    if (result.wholeFailure === null) {
      closeDecided(result.changed);
      await reread();
    }
    setWorking(false);
  };

  /* A pitch a batch decided is not left open over the rows it has left. */
  const closeDecided = (changed: readonly string[]) => {
    const id = openPitchId(addressNow.current);
    if (id !== null && changed.includes(rowKey({ kind: 'proposal', id }))) openPitch(null);
  };

  /** Sends a refused batch again without the pitch it was refused for, which stays ticked. */
  const decideOthers = async (batch: RefusedBatch) => {
    const others = othersOf(batch, selected);
    setWorking(true);
    const result = await applyVerdict(others, batch.call);

    if (result.wholeFailure === null) {
      const changed = new Set(result.changed);
      setSelected((was) => new Set([...was].filter((key) => !changed.has(key))));
      setHeld((was) => ({ ...was, rows: new Map(was.rows).set(rowKey(batch.refused), batch.refused) }));
      setRefusal(null);
      setOutcome(result);
      closeDecided(result.changed);
      await reread();
    } else {
      const again = refusedBatch(result.wholeFailure, others, batch.call);
      setRefusal(again);
      setOutcome(again ? null : result);
    }
    setWorking(false);
  };

  const failed = error !== null && (
    <div className="hatch-readiness-failed" role="alert">
      <p className="text-danger">Portfolio could not be read: {error}</p>
      {list === null && <Button onClick={next}>Try again</Button>}
    </div>
  );

  if (list === null) return failed || <p className="text-muted">Loading…</p>;

  const tree = treeShown(view);
  const heads = headed && headsShown(view);
  const waiting = list.proposals.length;
  const noArea = !proposalsView && list.done && list.rows.length === 0;

  const rows = proposalRows.length > 0 && (
    <ProposalRows
      rows={proposalRows}
      openId={openId}
      phone={phone}
      keyed={headed}
      selected={selected}
      onTick={person ? tick : undefined}
      onOpen={openPitch}
      open={openRow && <OnePitch key={openId} id={openId} onDecided={decidedOpen} onChanged={decided} />}
    />
  );

  /* The pitch the address names where no row holds it: decided, out of scope, or on a phone's cards. */
  const named = proposalsView && openId !== null && !openRow && (
    <OnePitch
      key={openId}
      id={openId}
      onDecided={decidedOpen}
      onChanged={decided}
      onClose={() => openPitch(null)}
      closeWords={pane === 'one' ? 'Back to the queue' : 'Close'}
    />
  );

  const paneButton = (to: ProposalsPane, words: string) => (
    <button type="button" aria-pressed={pane === to} onClick={() => showPane(to)}>
      {words}
    </button>
  );

  return (
    <>
      {proposalsView && (
        <>
          <ProposalsHead waiting={waiting} />
          <div className="hatch-ballot-switch" role="group" aria-label="View">
            {phone && paneButton('one', 'One at a time')}
            {paneButton('rows', phone ? 'List' : 'Waiting')}
            {paneButton('decided', 'Decided')}
          </div>
        </>
      )}
      {filed?.area && (
        <p className="hatch-pitch-filed" role="status">
          Made area <Link to={areaPath(filed.area.id)}>{filed.area.name}</Link>
        </p>
      )}
      {filed?.filed && (
        <p className="hatch-pitch-filed" role="status">
          Filed <Link to={`/issues/${filed.filed}`}>{filed.filed}</Link>
        </p>
      )}
      {person && (list.rows.length > 0 || proposalRows.length > 0) && (
        <AreaBulkToolbar
          selected={selected}
          rowsByKey={rowsByKey}
          projects={projects}
          nameOf={nameOf}
          kind={kind}
          loaded={loadedKeys.length}
          total={list.total}
          done={list.done}
          reading={reading}
          working={working}
          note={note}
          onClear={clearAll}
          onSelectLoaded={() => {
            setNote(null);
            setSelected((was) => selectLoaded(was, loadedKeys));
          }}
          onSelectEvery={() => void everyMatch()}
          onWrite={(form) => void write(form)}
        />
      )}
      {person && outcome && <AreaBulkOutcome result={outcome} onDismiss={() => setOutcome(null)} />}
      {person && refusal && (
        <RefusedBatchOutcome
          batch={refusal}
          selected={selected}
          working={working}
          onDecideOthers={() => void decideOthers(refusal)}
          onDismiss={() => setRefusal(null)}
        />
      )}
      {named}
      {noArea && narrowed(view) && <EmptyState message={emptyWords(view)} action={<Button onClick={onClear}>Clear</Button>} />}
      {noArea && !narrowed(view) && waiting === 0 && <EmptyState message={NO_AREA_WORDS} />}
      {list.rows.length > 0 && (
        <ul className="hatch-steer-list" aria-label="Areas">
          {list.rows.map((row, i) => (
            <Fragment key={row.id}>
              {heads && row.projectKey !== list.rows[i - 1]?.projectKey && (
                <ProjectLine projectKey={row.projectKey} mark={marks.find((m) => m.key === row.projectKey)} />
              )}
              <SteerRow
                row={row}
                phone={phone}
                now={now}
                tree={tree}
                keyed={headed && !heads}
                onOpen={open}
                onTick={person && isSelectable(row) ? tick : undefined}
                ticked={selected.has(rowKey(row))}
              />
            </Fragment>
          ))}
        </ul>
      )}
      {failed}
      {!list.done && (
        <div ref={setMore} className="hatch-steer-more">
          <Button variant="secondary" className="hatch-steer-more__press" onClick={next}>
            {moreWords(list, keys.length > 0)}
          </Button>
          {!proposalsView && waiting > 0 && (
            <Button variant="secondary" className="hatch-steer-more__press" onClick={onOpenProposals}>
              {proposalsPressWords(waiting)}
            </Button>
          )}
        </div>
      )}
      {!proposalsView && rows && (
        <>
          <ProposalsHead waiting={waiting} />
          {rows}
        </>
      )}
      {proposalsView && pane === 'rows' && (rows || (waiting === 0 && <p className="hatch-attention-empty">{pitchEmptyWords()}</p>))}
      {proposalsView && pane !== 'rows' && !(pane === 'one' && named) && (
        <PitchFlow pane={pane} onList={() => showPane('decided')} onDecided={decided} />
      )}
    </>
  );
}

function ProjectLine({ projectKey, mark }: { projectKey: string; mark: Project | undefined }) {
  return (
    <li className="hatch-steer-project">
      <h2 className="hatch-steer-project__head">
        <ProjectMark
          size="md"
          letters={projectKey}
          color={mark?.color ?? null}
          icon={mark?.icon ?? null}
          logoUrl={mark ? projectLogoUrl(mark) : null}
          title={mark?.name ?? projectKey}
        />
        <span className="hatch-steer-project__key">{projectKey}</span>
        {mark && <span className="hatch-steer-project__name">{mark.name}</span>}
      </h2>
    </li>
  );
}

const SteerRow = memo(function SteerRow({
  row,
  phone,
  now,
  tree,
  keyed,
  onOpen,
  onTick,
  ticked,
}: {
  row: ReadinessAreaRow;
  phone: boolean;
  now: Date;
  /** The row stands under the area above it, rather than naming it. */
  tree: boolean;
  /** The row says its project's key, where no line above it does. */
  keyed: boolean;
  onOpen: (id: number) => void;
  /** Where a person may tick the row: asked with the row's key and whether Shift was held. Absent, no checkbox is drawn. */
  onTick?: (key: string, shift: boolean) => void;
  ticked: boolean;
}) {
  const [el, setEl] = useState<HTMLLIElement | null>(null);
  const near = useNearViewport(el, String(row.id));
  const under = tree && row.parentId != null;
  const heading = row.heading === true;
  const above = row.path?.[row.path.length - 1];

  const classes = ['hatch-steer-row'];
  if (under) classes.push('hatch-steer-row--under');
  if (heading) classes.push('hatch-steer-row--heading');
  if (ticked) classes.push('hatch-steer-row--ticked');

  /* The name link carries the keyboard and the screen reader; the line is pressable too, a press of its own excepted. */
  const onClick = (e: MouseEvent<HTMLLIElement>) => {
    if ((e.target as Element).closest('a, button, input, label, .hatch-steer-row__more')) return;
    if (window.getSelection()?.toString()) return;
    onOpen(row.id);
  };

  return (
    <li ref={setEl} className={classes.join(' ')} onClick={onClick}>
      {onTick && (
        /* In Tab order before the name link. The click carries Shift, which a change event does not. */
        <label className="hatch-steer-row__tick">
          <input
            type="checkbox"
            checked={ticked}
            onChange={() => undefined}
            onClick={(e) => onTick(rowKey(row), e.shiftKey)}
          />
          <span className="hatch-visually-hidden">Select {row.name}</span>
        </label>
      )}
      <div className="hatch-steer-row__main">
        <div className="hatch-steer-row__line">
          <Link className="hatch-steer-row__name" to={productPath(row.id)}>
            {row.name}
            {tree && above && <span className="hatch-visually-hidden">, under {above}</span>}
          </Link>
          {keyed && <span className="hatch-steer-row__project">{row.projectKey}</span>}
          {!tree && above && <span className="hatch-steer-row__under">under {above}</span>}
          {near && !heading && <Standing row={row} />}
        </div>
        {near && (heading ? <div className="hatch-steer-row__meta">{HEADING_WORDS}</div> : <Facts row={row} phone={phone} now={now} />)}
      </div>
      <span className="hatch-steer-row__chevron" aria-hidden="true">
        ›
      </span>
    </li>
  );
});

/** The level, the climb and the work in flight, on the name's line. */
function Standing({ row }: { row: ReadinessAreaRow }) {
  const level = levelWords(row);
  const climb = climbWords(row);

  return (
    <>
      {level && <span className="hatch-steer-pill">{level}</span>}
      {climb && (
        <>
          <span className={`hatch-steer-pill hatch-steer-pill--${climb.tone}`}>{climb.pill}</span>
          {(climb.lead || climb.keys.length > 0) && (
            <span className="hatch-steer-row__work">
              {climb.lead}
              {climb.keys.map((key, i) => (
                <Fragment key={key}>
                  {i > 0 ? ', ' : climb.lead ? ' ' : null}
                  <IssueKey issueKey={key} />
                </Fragment>
              ))}
            </span>
          )}
        </>
      )}
    </>
  );
}

function IssueKey({ issueKey }: { issueKey: string }) {
  return (
    <Link className="hatch-steer-key" to={`/issues/${issueKey}`}>
      {issueKey}
    </Link>
  );
}

/** Under the name: who it waits on, then the goal, numbers, cost and when it moved. A phone's card keeps the first of
    the numbers and puts the rest behind **More**. */
function Facts({ row, phone, now }: { row: ReadinessAreaRow; phone: boolean; now: Date }) {
  const [open, setOpen] = useState(false);
  const numbers = row.numbers ?? [];
  const shaping = shapingWords(row);
  const id = `steer-more-${row.id}`;

  const shapingPart = shaping && (
    <>
      {shaping.lead}
      {shaping.key && (
        <>
          {' '}
          <IssueKey issueKey={shaping.key} />
        </>
      )}
    </>
  );
  const drafts = draftWords(row);
  const draftsPart = drafts && <Link to={nextLevelsPath(row.id, [])}>{drafts}</Link>;
  const started = row.startedByAgent && startWords(row.startedByAgent, now);

  const parts: ReactNode[] = [
    goalWords(row),
    ...(phone ? numbers.slice(0, 1) : numbers).map((n) => <NumberPart key={n.name} n={n} />),
    row.cost && costWords(row.cost),
    row.movedAt && movedWords(row.movedAt, now),
    !phone && draftsPart,
    !phone && shapingPart,
    !phone && started,
  ].filter(Boolean);

  return (
    <>
      {row.waitsOn && <div className="hatch-steer-row__waits">{phone ? WAITS_WORDS : `${WAITS_WORDS}: ${row.waitsOn.why}`}</div>}
      <div className="hatch-steer-row__meta">
        {parts.map((part, i) => (
          <Fragment key={i}>
            {i > 0 && ' · '}
            <span>{part}</span>
          </Fragment>
        ))}
      </div>
      {phone && hasMore(row) && (
        <div className="hatch-steer-row__more">
          <button
            type="button"
            className="hatch-steer-row__more-press"
            aria-expanded={open}
            aria-controls={id}
            onClick={() => setOpen((was) => !was)}
          >
            More<span className="hatch-visually-hidden"> about {row.name}</span>
          </button>
          <div id={id} className="hatch-steer-row__meta" hidden={!open}>
            {numbers.slice(1).map((n) => (
              <div key={n.name}>
                <NumberPart n={n} />
              </div>
            ))}
            {draftsPart && <div>{draftsPart}</div>}
            {shapingPart && <div>{shapingPart}</div>}
            {started && <div>{started}</div>}
            {row.waitsOn && <div>{row.waitsOn.why}</div>}
          </div>
        </div>
      )}
    </>
  );
}

function NumberPart({ n }: { n: ReadinessNumber }) {
  const words = numberWords(n);

  return (
    <>
      {words.text}
      {words.changes.map((change, i) => (
        <Fragment key={change.text}>
          {i > 0 ? ', ' : ' '}
          <span className={`hatch-steer-change hatch-steer-change--${change.tone}`}>{change.text}</span>
        </Fragment>
      ))}
    </>
  );
}
