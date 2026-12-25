import { useCallback, useState } from 'react';
import { Link, useLocation, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { Button, EmptyState, PageHeader, SegmentedControl } from '@hatch/ui';
import { getAreaNumbers, getAreaPage } from '../api/client';
import { AreaFoot } from '../components/AreaFoot';
import { PitchSource } from '../components/PitchCard';
import { ProductLine } from '../components/ProductLine';
import { History, NextLevelsPart, ReadinessCapabilities } from '../components/ReadinessDetail';
import type { Shape } from '../components/ReadinessDetail';
import { ReadinessGoal } from '../components/ReadinessGoal';
import { ScopeGate } from '../components/ScopeGate';
import { ShapeNextLevelsDialog } from '../components/ShapeNextLevelsDialog';
import { HttpError } from '../lib/errors';
import { pitchPath } from '../lib/pitches';
import {
  chartPath,
  costRows,
  idInPath,
  levelByWeek,
  numbersByWeek,
  PRODUCT_TABS,
  tabInAddress,
  WEEKS,
  withTab,
} from '../lib/productPage';
import type { ProductTab } from '../lib/productPage';
import { labelOf, levelsOf } from '../lib/readinessLadder';
import type { LevelLabel, ScaleLevel } from '../lib/readinessLadder';
import { mayShape } from '../lib/readinessShaping';
import { noteByline } from '../lib/readinessSince';
import { numberWords } from '../lib/readinessSteer';
import { scopedPath, scopeSearch } from '../lib/scope';
import { moneyPhrase } from '../lib/workLog';
import { useLoaded } from '../lib/useLoaded';
import { useMe } from '../lib/useMe';
import { useScope } from '../lib/useScope';
import type { AreaNumber, Pitch, PitchState, ReadinessArea, ReadinessAreaPage } from '../types';

/** One product area at its own address, with its level, climb, capabilities, history, numbers and cost. */
export function ProductPage() {
  const id = idInPath(useParams().id);
  return (
    <ScopeGate>
      {/* Keyed on the area, so one area's read is never drawn under another's address. */}
      <ProductContent key={id ?? 'none'} id={id} />
    </ScopeGate>
  );
}

/** A read of the page; `page` is null where there is no such area for this caller. */
interface Read {
  page: ReadinessAreaPage | null;
}

function ProductContent({ id }: { id: number | undefined }) {
  const scope = useScope();
  const { me } = useMe();
  const scopeKeys = scope.isScoped ? scope.keys : [];

  const load = useCallback(async (): Promise<Read | null> => {
    /* No read before the provider's project list has landed: until then the scope cannot be told. */
    if (!scope.loaded) return null;
    if (id === undefined) return { page: null };
    try {
      return { page: await getAreaPage(id) };
    } catch (e) {
      if (e instanceof HttpError && e.status === 404) return { page: null };
      throw e;
    }
  }, [scope.loaded, id]);

  const { data, error, reload } = useLoaded<Read | null>(load);

  if (error !== null && !data) {
    return (
      <div className="hatch-page">
        <div role="alert">
          <p className="text-danger">The page could not be read: {error}</p>
          <Button onClick={reload}>Try again</Button>
        </div>
      </div>
    );
  }
  if (!data || !scope.loaded) return <p className="text-muted">Loading…</p>;

  const { page } = data;
  if (page === null || (scope.isScoped && !scope.ids.includes(page.project.id))) {
    return <NothingHere scopeKeys={scopeKeys} />;
  }

  return (
    <ProductBody
      page={page}
      now={new Date()}
      offsetMinutes={-new Date().getTimezoneOffset()}
      scopeKeys={scopeKeys}
      canShape={mayShape(me)}
      onChanged={reload}
    />
  );
}

/** The page's not-found: an area that is not there and one the caller may not see read the same. */
export function NothingHere({ scopeKeys }: { scopeKeys: string[] }) {
  return (
    <div className="hatch-page">
      <EmptyState message="Nothing here" action={<Link to={scopedPath('/portfolio', scopeKeys)}>Back to Portfolio</Link>} />
    </div>
  );
}

/** The page under its gate and its load, apart from both so a test can draw it from props. */
export function ProductBody({
  page,
  now,
  offsetMinutes,
  scopeKeys,
  canShape = false,
  onChanged,
}: {
  page: ReadinessAreaPage;
  now: Date;
  /** The reader's clock, minutes east of UTC. */
  offsetMinutes: number;
  scopeKeys: string[];
  /** Whether a person may shape the areas (`mayShape`): a key's browser may not. */
  canShape?: boolean;
  onChanged: () => Promise<void> | void;
}) {
  const { area, project, path, pitch } = page;
  const [params] = useSearchParams();
  const { pathname } = useLocation();
  const navigate = useNavigate();
  const tab = tabInAddress(params);
  const levels = levelsOf(page.levels, project.ladder);
  const label = labelOf(project.ladder);
  const [asking, setAsking] = useState(false);

  const shape: Shape | undefined = canShape ? { project, onChanged, onShapeNext: () => setAsking(true) } : undefined;

  const onSelect = (next: ProductTab) => {
    if (next === tab) return;
    navigate({ pathname, search: scopeSearch(withTab(params, next)) });
  };

  const closeAsk = () => {
    setAsking(false);
    /* The press that opened it is gone once the ask is on its way, so focus goes to the tab in force. */
    setTimeout(() => {
      if (document.activeElement === document.body) document.querySelector<HTMLElement>('.hatch-product-page__tabs [aria-pressed="true"]')?.focus();
    });
  };

  return (
    <div className="hatch-page hatch-product-page">
      <p className="hatch-product-page__back">
        <Link className="hatch-readiness-link" to={chartPath(area.id, scopeKeys)}>
          Back to the list
        </Link>
      </p>
      <PageHeader
        title={area.name}
        description={[project.name, ...path].join(' › ')}
        actions={
          <Link className="hatch-readiness-link hatch-product-page__view" to={scopedPath('/board', [project.key])}>
            View the product
          </Link>
        }
      />
      <SegmentedControl className="hatch-product-page__tabs" label="Show" options={PRODUCT_TABS} value={tab} onSelect={onSelect} />

      {tab === 'overview' && (
        <Overview area={area} pitch={pitch} levels={levels} label={label} now={now} offsetMinutes={offsetMinutes} scopeKeys={scopeKeys} shape={shape} />
      )}
      {tab === 'capabilities' && (
        <div className="hatch-product-page__panel">
          <ReadinessCapabilities area={area} levels={levels} scopeKeys={scopeKeys} now={now} offsetMinutes={offsetMinutes} shape={shape} />
        </div>
      )}
      {tab === 'history' && (
        <div className="hatch-product-page__panel">
          <h2 className="hatch-readiness-detail__heading">History</h2>
          <History
            area={area}
            now={now}
            offsetMinutes={offsetMinutes}
            label={label}
            all
            above={(events) => <ProductLine name={label} values={levelByWeek(events, now, WEEKS)} domain={[0, 9]} />}
          />
        </div>
      )}
      {tab === 'numbers' && <Numbers area={area} now={now} />}
      {tab === 'cost' && <Cost area={area} levels={levels} />}

      {asking && shape && (
        <ShapeNextLevelsDialog projects={[project]} projectId={project.id} areaId={area.id} scopeKeys={scopeKeys} onChanged={onChanged} onClose={closeAsk} />
      )}
    </div>
  );
}

const PITCH_STATE_WORDS: Record<PitchState, string> = { waiting: 'Waiting', turned_down: 'Turned down', filed: 'Filed' };

/** The pitch the area was made from, and the seeds that pitch drew on. */
function CameFrom({ pitch }: { pitch: Pitch }) {
  const seeds = pitch.drewOn ?? [];

  return (
    <section className="hatch-product-page__card">
      <h2 className="hatch-readiness-detail__heading">Where it came from</h2>
      <p>
        {/* A title is from outside: a text child, never markdown. */}
        <Link to={pitchPath(pitch.id)}>{pitch.title}</Link>
      </p>
      <p className="text-muted">
        <PitchSource pitch={pitch} /> · {PITCH_STATE_WORDS[pitch.state]}
      </p>
      {seeds.length > 0 && (
        <>
          <h3 className="hatch-readiness-detail__heading">Seeds</h3>
          <ul className="hatch-product-page__seeds">
            {seeds.map((seed) => (
              <li key={seed.id}>
                <Link to={pitchPath(seed.id)}>{seed.title}</Link> <span className="text-muted">from {seed.source}</span>
              </li>
            ))}
          </ul>
        </>
      )}
    </section>
  );
}

function Overview({
  area,
  pitch,
  levels,
  label,
  now,
  offsetMinutes,
  scopeKeys,
  shape,
}: {
  area: ReadinessArea;
  pitch: Pitch | null | undefined;
  levels: ScaleLevel[];
  label: LevelLabel;
  now: Date;
  offsetMinutes: number;
  scopeKeys: string[];
  shape?: Shape;
}) {
  const level = area.level === null ? undefined : levels.find((l) => l.level === area.level);
  /* A heading keeps any note it had, and does not draw it. */
  const byline = area.level === null ? null : noteByline(area, now, offsetMinutes);

  return (
    <div className="hatch-product-page__panel">
      <section className="hatch-product-page__card">
        <h2 className="hatch-readiness-detail__heading">Level</h2>
        {area.level === null ? (
          <p>A heading, with no level of its own.</p>
        ) : (
          <>
            <p className="hatch-product-page__level">
              <strong>
                {label} {area.level}
              </strong>{' '}
              {area.levelName}
              {area.stageName && <span className="text-muted"> · {area.stageName}</span>}
            </p>
            {level?.meaning && <p className="text-muted">{level.meaning}</p>}
          </>
        )}
        {area.summary && <p>{area.summary}</p>}
      </section>

      {area.level !== null && (
        <ReadinessGoal area={area} levels={levels} label={label} scopeKeys={scopeKeys} now={now} onChanged={shape?.onChanged} projectKey={shape?.project.key} />
      )}
      {area.level !== null && <NextLevelsPart area={area} label={label} scopeKeys={scopeKeys} shape={shape} />}

      {pitch && <CameFrom pitch={pitch} />}

      {byline && (
        <section className="hatch-product-page__card">
          <h2 className="hatch-readiness-detail__heading">Note</h2>
          <p>
            <strong>{byline}</strong> {area.note}
          </p>
          {area.noteStale && <p className="text-muted">Written before the level last changed.</p>}
        </section>
      )}

      {shape && <AreaFoot area={area} project={shape.project} onChanged={shape.onChanged} />}
    </div>
  );
}

function Numbers({ area, now }: { area: ReadinessArea; now: Date }) {
  /* Keyed on the area as read, so a re-read of the page reads the numbers again. */
  const load = useCallback(() => getAreaNumbers(area.id), [area]);
  const { data: rows, error, reload } = useLoaded<AreaNumber[]>(load);
  const latest = area.numbers ?? [];

  if (latest.length === 0) {
    return (
      <div className="hatch-product-page__panel">
        <p className="text-muted">No number is posted on it.</p>
      </div>
    );
  }

  const lines = rows === null ? [] : numbersByWeek(rows, now, WEEKS);

  return (
    <div className="hatch-product-page__panel">
      {error !== null && (
        <div role="alert">
          <p className="text-danger">The lines could not be read: {error}</p>
          <Button onClick={reload}>Try again</Button>
        </div>
      )}
      {latest.map((n) => {
        const words = numberWords(n);
        const line = lines.find((l) => l.name === n.name);
        return (
          <section key={n.name} className="hatch-product-page__card">
            <h2 className="hatch-product-page__number">{words.text}</h2>
            <p className="hatch-product-page__changes">
              {words.changes.length === 0 ? (
                <span className="text-muted">No earlier value to compare.</span>
              ) : (
                words.changes.map((change) => (
                  <span key={change.text} className={`hatch-product-page__change hatch-product-page__change--${change.tone}`}>
                    {change.text}
                  </span>
                ))
              )}
            </p>
            {line ? <ProductLine name={n.name} values={line.values} /> : error === null && <p className="text-muted">Loading…</p>}
          </section>
        );
      })}
    </div>
  );
}

/** `1 unpriced session`, or `3 unpriced sessions`. */
const unpricedWords = (n: number) => `${n} unpriced ${n === 1 ? 'session' : 'sessions'}`;

function Cost({ area, levels }: { area: ReadinessArea; levels: ScaleLevel[] }) {
  const cost = area.cost;

  if (!cost || cost.byLevel.length === 0) {
    return (
      <div className="hatch-product-page__panel">
        <p className="text-muted">No session has worked on it yet.</p>
      </div>
    );
  }

  return (
    <div className="hatch-product-page__panel">
      <table className="hatch-product-cost">
        <thead>
          <tr>
            <th scope="col">Level</th>
            <th scope="col">Spent</th>
            <th scope="col">Unpriced sessions</th>
          </tr>
        </thead>
        <tbody>
          {costRows(cost, levels).map((row) => (
            <tr key={row.level ?? 'none'}>
              <th scope="row">{row.name}</th>
              <td>{moneyPhrase(row.spentUsd)}</td>
              <td>{row.unpricedSessions}</td>
            </tr>
          ))}
        </tbody>
        <tfoot>
          <tr>
            <th scope="row">Total</th>
            <td>{moneyPhrase(cost.spentUsd)}</td>
            <td>{cost.unpricedSessions}</td>
          </tr>
        </tfoot>
      </table>
      {cost.unpricedSessions > 0 && <p className="text-muted">The total leaves out {unpricedWords(cost.unpricedSessions)}.</p>}
    </div>
  );
}
