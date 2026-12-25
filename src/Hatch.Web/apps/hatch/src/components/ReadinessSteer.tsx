/* The Steer side of the Readiness page: every area of the projects in scope as one row each, read a page at a time as
   the reader nears the end. The words are lib/readinessSteer's.

   Every row draws its indent and its name link at once, so Tab and a screen reader reach every row; the rest of a row is
   drawn once it comes near, over a height held for it. */

import { Fragment, memo, useCallback, useEffect, useRef, useState } from 'react';
import type { MouseEvent, ReactNode } from 'react';
import { Button, EmptyState, PageHeader, ProjectMark } from '@hatch/ui';
import { Link, useNavigate } from 'react-router-dom';
import { getReadinessAreas } from '../api/client';
import { AmbitionViewSwitch } from './AmbitionViewSwitch';
import { message } from '../lib/errors';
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
  moreWords,
  movedWords,
  numberWords,
  productPath,
  shapingWords,
  startWords,
} from '../lib/readinessSteer';
import type { ReadinessMode, SteerList } from '../lib/readinessSteer';
import { useNearViewport } from '../lib/useNearViewport';
import { useScope } from '../lib/useScope';
import { usePhone } from '../lib/viewport';
import type { Project, ReadinessAreaRow, ReadinessNumber } from '../types';

/** The most rows one page holds, which the server also caps at. */
const PAGE = 200;

/** No project's rows left out: one array, so the list's read is not remade on each draw. */
const EVERY_ROW: string[] = [];

export function ReadinessSteer({ onView }: { onView: (mode: ReadinessMode) => void }) {
  const scope = useScope();
  const scopeKey = scope.isScoped ? scope.keys.join(',') : '';

  return (
    <div className="hatch-page hatch-readiness-page">
      <PageHeader
        title="Portfolio"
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
  const [list, setList] = useState<SteerList | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [now] = useState(() => new Date());
  const busy = useRef(false);
  const offset = list?.received ?? 0;

  const next = useCallback(() => {
    if (busy.current) return;
    busy.current = true;
    setError(null);
    getReadinessAreas(projectId, offset, PAGE)
      .then(
        (page) => setList((held) => appendPage(held, page, keys)),
        (err: unknown) => setError(message(err)),
      )
      .finally(() => {
        busy.current = false;
      });
  }, [projectId, offset, keys]);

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

  const failed = error !== null && (
    <div className="hatch-readiness-failed" role="alert">
      <p className="text-danger">Portfolio could not be read: {error}</p>
      {list === null && <Button onClick={next}>Try again</Button>}
    </div>
  );

  if (list === null) return failed || <p className="text-muted">Loading…</p>;

  if (list.done && list.rows.length === 0) return <EmptyState message={NO_AREA_WORDS} />;

  return (
    <>
      {list.rows.length > 0 && (
        <ul className="hatch-steer-list" aria-label="Areas">
          {list.rows.map((row, i) => (
            <Fragment key={row.id}>
              {headed && row.projectKey !== list.rows[i - 1]?.projectKey && (
                <ProjectLine projectKey={row.projectKey} mark={marks.find((m) => m.key === row.projectKey)} />
              )}
              <SteerRow row={row} phone={phone} now={now} onOpen={open} />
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
}: {
  row: ReadinessAreaRow;
  phone: boolean;
  now: Date;
  onOpen: (id: number) => void;
}) {
  const [el, setEl] = useState<HTMLLIElement | null>(null);
  const near = useNearViewport(el, String(row.id));
  const under = row.parentId != null;
  const heading = row.heading === true;
  const above = row.path?.[row.path.length - 1];

  const classes = ['hatch-steer-row'];
  if (under) classes.push('hatch-steer-row--under');
  if (heading) classes.push('hatch-steer-row--heading');

  /* The name link carries the keyboard and the screen reader; the line is pressable too, a press of its own excepted. */
  const onClick = (e: MouseEvent<HTMLLIElement>) => {
    if ((e.target as Element).closest('a, button, .hatch-steer-row__more')) return;
    if (window.getSelection()?.toString()) return;
    onOpen(row.id);
  };

  return (
    <li ref={setEl} className={classes.join(' ')} onClick={onClick}>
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
