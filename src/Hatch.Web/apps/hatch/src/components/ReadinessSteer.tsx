/* The Steer side of the Readiness page: every area of the projects in scope as one row each, read a page at a time as
   the reader nears the end. The words are lib/readinessSteer's.

   Every row draws its indent and its name link at once, so Tab and a screen reader reach every row; the rest of a row is
   drawn once it comes near, over a height held for it. */

import { Fragment, memo, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { MouseEvent, ReactNode } from 'react';
import { Button, EmptyState, PageHeader, ProjectMark } from '@hatch/ui';
import { Link, useNavigate } from 'react-router-dom';
import { getReadinessAreas } from '../api/client';
import { AmbitionViewSwitch } from './AmbitionViewSwitch';
import { AreaBulkOutcome, AreaBulkToolbar } from './AreaBulkToolbar';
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
import { message } from '../lib/errors';
import { mayShape } from '../lib/readinessShaping';
import { projectLogoUrl } from '../lib/projectLogo';
import {
  HEADING_WORDS,
  NO_AREA_WORDS,
  WAITS_WORDS,
  appendPage,
  climbWords,
  costWords,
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
import { useNearViewport } from '../lib/useNearViewport';
import { useMe } from '../lib/useMe';
import { useScope } from '../lib/useScope';
import { usePhone } from '../lib/viewport';
import type { Project, ReadinessAreaProject, ReadinessAreaRow, ReadinessNumber } from '../types';

/** The most rows one page holds, which the server also caps at. */
const PAGE = EVERY_MATCH_PAGE;

/** No project's rows left out: one array, so the list's read is not remade on each draw. */
const EVERY_ROW: string[] = [];

export function ReadinessSteer({ onView }: { onView: (mode: ReadinessMode) => void }) {
  const scope = useScope();
  const scopeKey = scope.isScoped ? scope.keys.join(',') : '';

  return (
    <div className="hatch-page hatch-readiness-page">
      <PageHeader
        title="Readiness"
        switcher={<AmbitionViewSwitch mode="steer" onView={onView} />}
        description="Every area of the projects in scope, its level, its climb, its cost and what waits on a person."
      />
      {scope.loaded ? (
        /* Keyed on the scope, so a change of it starts the list again. */
        <SteerList
          key={scopeKey}
          projectId={scope.isScoped && scope.ids.length === 1 ? scope.ids[0] : undefined}
          keys={scope.isScoped && scope.ids.length > 1 ? scope.keys : EVERY_ROW}
          headed={scope.projects.length > 1}
          marks={scope.allProjects}
        />
      ) : (
        <p className="text-muted">Loading…</p>
      )}
    </div>
  );
}

function SteerList({
  projectId,
  keys,
  headed,
  marks,
}: {
  /** The one project to ask for, or none to read every project in the caller's scope. */
  projectId: number | undefined;
  /** The keys to keep the rows of, where several projects are picked; empty to keep every row. */
  keys: string[];
  /** Several projects are shown, so each one's rows are headed by its mark, key and name. */
  headed: boolean;
  marks: Project[];
}) {
  const navigate = useNavigate();
  const phone = usePhone();
  const { me } = useMe();
  const person = mayShape(me);
  const [list, setList] = useState<SteerList | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [now] = useState(() => new Date());
  const busy = useRef(false);
  /* Counted up by each read of the list from its start, so a page still in flight for the one before is dropped. */
  const generation = useRef(0);
  const offset = list?.received ?? 0;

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
  const lastTicked = useRef<string | null>(null);

  const next = useCallback(() => {
    if (busy.current) return;
    busy.current = true;
    setError(null);
    const mine = generation.current;
    getReadinessAreas(projectId, offset, PAGE)
      .then(
        (page) => {
          if (mine === generation.current) setList((was) => appendPage(was, page, keys));
        },
        (err: unknown) => {
          if (mine === generation.current) setError(message(err));
        },
      )
      .finally(() => {
        if (mine === generation.current) busy.current = false;
      });
  }, [projectId, offset, keys]);

  /** Reads the list again from its start, keeping what is on screen until the first page is back. */
  const reread = useCallback(async () => {
    const mine = ++generation.current;
    busy.current = true;
    try {
      const page = await getReadinessAreas(projectId, 0, PAGE);
      if (mine === generation.current) setList(appendPage(null, page, keys));
    } catch (err) {
      if (mine === generation.current) setError(message(err));
    } finally {
      if (mine === generation.current) busy.current = false;
    }
  }, [projectId, keys]);

  /* The first page is asked for at once, and each later one when the press after the rows comes near. A page that
     failed waits for the press. */
  const [more, setMore] = useState<HTMLDivElement | null>(null);
  const near = useNearViewport(more, String(offset));
  const wanted = list === null || (!list.done && near);
  useEffect(() => {
    if (wanted && error === null) next();
  }, [wanted, error, next]);

  const navigateRef = useRef(navigate);
  useEffect(() => {
    navigateRef.current = navigate;
  });
  const open = useCallback((id: number) => navigateRef.current(productPath(id)), []);

  const rowsByKey = useMemo(() => {
    const byKey = new Map(held.rows);
    for (const row of list?.rows ?? []) byKey.set(rowKey(row), row);
    return byKey;
  }, [list, held.rows]);
  const projects = useMemo(() => mergeProjects(held.projects, list?.projects), [held.projects, list]);
  const nameOf = useCallback((projectKey: string) => marks.find((m) => m.key === projectKey)?.name ?? projectKey, [marks]);
  const selectableKeys = useMemo(() => (list?.rows ?? []).filter(isSelectable).map(rowKey), [list]);
  const kind = selectionKind(selected, rowsByKey);

  /* The ticks are the shared state; a row asks to change one, and a shift-click asks for the run since the last. */
  const tick = useCallback(
    (key: string, shift: boolean) => {
      setNote(null);
      /* Read now: the updater below runs after `lastTicked` is moved on to this row. */
      const from = lastTicked.current;
      setSelected((was) => (shift && from !== null ? toggleRun(was, selectableKeys, from, key) : toggleOne(was, key)));
      lastTicked.current = key;
    },
    [selectableKeys],
  );

  const clearAll = () => {
    setSelected(clear());
    setNote(null);
    lastTicked.current = null;
  };

  const everyMatch = async () => {
    if (list === null) return;
    setReading(true);
    setNote(null);
    try {
      const every = await selectEveryMatch({ projectId, keys }, capFor('area'));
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
    setOutcome(result);
    if (result.wholeFailure === null) await reread();
    setWorking(false);
  };

  const failed = error !== null && (
    <div className="hatch-readiness-failed" role="alert">
      <p className="text-danger">Readiness could not be read: {error}</p>
      {list === null && <Button onClick={next}>Try again</Button>}
    </div>
  );

  if (list === null) return failed || <p className="text-muted">Loading…</p>;

  if (list.done && list.rows.length === 0) return <EmptyState message={NO_AREA_WORDS} />;

  return (
    <>
      {person && list.rows.length > 0 && (
        <AreaBulkToolbar
          selected={selected}
          rowsByKey={rowsByKey}
          projects={projects}
          nameOf={nameOf}
          kind={kind}
          loaded={selectableKeys.length}
          total={list.total}
          done={list.done}
          reading={reading}
          working={working}
          note={note}
          onClear={clearAll}
          onSelectLoaded={() => {
            setNote(null);
            setSelected((was) => selectLoaded(was, selectableKeys));
          }}
          onSelectEvery={() => void everyMatch()}
          onWrite={(form) => void write(form)}
        />
      )}
      {person && outcome && (
        <AreaBulkOutcome result={outcome} onDismiss={() => setOutcome(null)} />
      )}
      {list.rows.length > 0 && (
        <ul className="hatch-steer-list" aria-label="Areas">
          {list.rows.map((row, i) => (
            <Fragment key={row.id}>
              {headed && row.projectKey !== list.rows[i - 1]?.projectKey && (
                <ProjectLine projectKey={row.projectKey} mark={marks.find((m) => m.key === row.projectKey)} />
              )}
              <SteerRow
                row={row}
                phone={phone}
                now={now}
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
        </div>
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
  onOpen,
  onTick,
  ticked,
}: {
  row: ReadinessAreaRow;
  phone: boolean;
  now: Date;
  onOpen: (id: number) => void;
  /** Where a person may tick the row: asked with the row's key and whether Shift was held. Absent, no checkbox is drawn. */
  onTick?: (key: string, shift: boolean) => void;
  ticked: boolean;
}) {
  const [el, setEl] = useState<HTMLLIElement | null>(null);
  const near = useNearViewport(el, String(row.id));
  const under = row.parentId != null;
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
            {above && <span className="hatch-visually-hidden">, under {above}</span>}
          </Link>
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
  const started = row.startedByAgent && startWords(row.startedByAgent, now);

  const parts: ReactNode[] = [
    goalWords(row),
    ...(phone ? numbers.slice(0, 1) : numbers).map((n) => <NumberPart key={n.name} n={n} />),
    row.cost && costWords(row.cost),
    row.movedAt && movedWords(row.movedAt, now),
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
