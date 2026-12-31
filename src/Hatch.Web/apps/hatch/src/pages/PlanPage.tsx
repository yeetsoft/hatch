import { useCallback, useEffect } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { Button, Card, EmptyState, Field, PageHeader, Text } from '@hatch/ui';
import { getPlan, getProjects, getStatuses } from '../api/client';
import { StatusMeter } from '../components/StatusMeter';
import { StatusPill } from '../components/StatusPill';
import { TypeTile } from '../components/TypeGlyph';
import { scrubbedProject } from '../lib/filter';
import { inheritedMark } from '../lib/inherited';
import { BOARD } from '../lib/nav';
import { orderPlan, planProjectId } from '../lib/plan';
import { useLoaded } from '../lib/useLoaded';
import { useScope } from '../lib/useScope';
import type { Plan, PlanEntry, Project, Status } from '../types';
import { ScopeGate } from '../components/ScopeGate';

/** The URL's whole vocabulary here: which project, by key. */
const PROJECT = 'project';

/** The three reads this page is made of, arriving together so a half-drawn
    page is never a state - a meter without its statuses is a bar with no
    colours, and a picker without its projects is an empty select. */
interface PlanView {
  plan: Plan;
  statuses: Status[];
  projects: Project[];
  /** The scope this was fetched under, in the form `scopeKey` below takes. */
  scopeKey: string;
}

/**
 * The screen the epic is named for: every epic in the house with a meter under
 * it, so the operator can pick the one worth furthering today.
 *
 * It does not fetch the board. The board is seven hundred cards this page has
 * no use for, and the whole reason `/api/plan` exists as its own read is
 * that the arithmetic is done on the server once rather than re-derived here
 * from every card in the tracker.
 */
export function PlanPage() {
  return (
    <ScopeGate>
      <PlanContent />
    </ScopeGate>
  );
}

function PlanContent() {
  const [params, setParams] = useSearchParams();
  const chosen = params.get(PROJECT) ?? '';
  const scope = useScope();

  /* The scope in force, as one string: `scope.keys` is empty until the
     provider's own project list lands, so a plan fetched before that was
     fetched unscoped, and this is what tells the two apart. Keys hold no
     comma (see useScope). */
  const scopeKey = scope.isScoped ? scope.keys.join(',') : '';

  /* Wrapped so useLoaded's effect has a stable dependency, and keyed on the
     chosen project so picking one is a refetch rather than a filter applied
     here - the server scopes both halves of the plan, including the loose
     bucket, and a client-side filter would get the second half wrong. */
  const load = useCallback(async (): Promise<PlanView> => {
    const [allProjects, statuses] = await Promise.all([getProjects(), getStatuses()]);

    /* From this page's own fetch rather than the scope provider's list: that
       one can land after this, and an empty list would scrub everything. */
    const offered = scope.isScoped ? allProjects.filter((p) => scope.keys.includes(p.key)) : allProjects;

    /* The plan waits on the project list rather than going out beside it,
       because the URL holds a key - the thing a person would type or paste -
       and the API takes an id. The key is looked up among the offered
       projects, and a key naming none of them reads as nothing chosen. */
    return {
      plan: await getPlan(planProjectId(chosen, offered, scope.isScoped)),
      statuses,
      projects: offered,
      scopeKey,
    };
  }, [chosen, scope.isScoped, scope.keys, scopeKey]);

  const { data, error } = useLoaded<PlanView>(load);

  /* Only a plan fetched for the scope now in force is drawn. The provider's
     list can land after this page's first read, and until the refetch it
     triggers resolves `data` is still the unscoped one - drawing it would
     flash every project outside the scope. */
  const current = data !== null && scope.loaded && data.scopeKey === scopeKey;

  useEffect(() => {
    if (!data || !current) return;
    // A key in the URL that names no offered project reads as nothing chosen,
    // and the param is dropped - the picker has nothing to show it as.
    if (scrubbedProject(chosen, data.projects) === chosen) return;
    const next = new URLSearchParams(params);
    next.delete(PROJECT);
    setParams(next, { replace: true });
  }, [data, current, chosen, params, setParams]);

  function choose(key: string) {
    const next = new URLSearchParams(params);
    if (key) next.set(PROJECT, key);
    else next.delete(PROJECT);
    // Replaced rather than pushed: flipping a picker is not a place somebody
    // wants six presses of Back to walk them through.
    setParams(next, { replace: true });
  }

  if (error && !data) return <p className="text-danger">{error}</p>;
  if (!data || !current) return <p className="text-muted">Loading…</p>;

  const { plan, statuses, projects } = data;
  const { live, finished } = orderPlan(plan.epics);
  const empty = plan.epics.length === 0 && plan.loose.leaves === 0;

  return (
    <div className="hatch-page">
      <PageHeader
        title="Plan"
        description="Every epic, ambition and work ticket with children, and how far along it is. The nearest the line is at the top."
        /* Only when there is a choice to make. One project makes this a
           control with a single option, and Hatch ships to operators who will
           have several - so it is written for both and shown for one. */
        actions={
          projects.length > 1 && (
            <Field label="Project" className="hatch-plan-picker">
              <select value={chosen} onChange={(e) => choose(e.target.value)}>
                <option value="">{scope.isScoped ? 'All in scope' : 'All projects'}</option>
                {projects.map((project) => (
                  <option key={project.id} value={project.key}>
                    {project.key} — {project.name}
                  </option>
                ))}
              </select>
            </Field>
          )
        }
      />

      {error && <p className="text-danger">{error}</p>}

      {empty ? (
        <EmptyState
          message="Nothing is filed yet. The plan is a picture of the board, and the board is empty."
          action={
            <Button as={Link} to={BOARD} variant="primary">
              Go to the board
            </Button>
          }
        />
      ) : (
        <>
          {live.map((entry) => (
            <EpicCard key={entry.issue.key} entry={entry} statuses={statuses} />
          ))}

          {/* Not a card, and collapsed: finished work is context, not the
              page. <details> because the browser already knows how to open
              and close one, from the keyboard and to a screen reader. */}
          {finished.length > 0 && (
            <details className="hatch-plan-finished">
              <summary>
                Finished
                <span className="hatch-plan-finished-count">{finished.length}</span>
              </summary>
              {finished.map((entry) => (
                <EpicCard key={entry.issue.key} entry={entry} statuses={statuses} />
              ))}
            </details>
          )}

          {/* Last, and only when it holds something. Its job is to stop this
              view quietly hiding half the tracker from an operator who filed a
              story without a parent - so it is one line and a bar, not an epic
              pretending to be one. */}
          {plan.loose.leaves > 0 && (
            <Card>
              <div className="hatch-plan-head">
                <span className="hatch-plan-title">Under no epic</span>
              </div>
              <Text tone="muted">
                Work with no epic or parent work ticket above it. It is on the board, but has no row of its own here.
              </Text>
              <StatusMeter rollup={plan.loose} statuses={statuses} size="lg" counts />
            </Card>
          )}
        </>
      )}
    </div>
  );
}

/** One root epic and everything drawn inside it. */
export function EpicCard({ entry, statuses }: { entry: PlanEntry; statuses: Status[] }) {
  return (
    <Card>
      <EpicRow entry={entry} statuses={statuses} top />
    </Card>
  );
}

/**
 * An epic's line: what it is, where it is, and how far along it is - with the
 * epics beneath it drawn the same way, one indent per level.
 *
 * The indent comes from the recursion rather than from a depth counter: each
 * level wraps its children in one nested box with one step of padding, so
 * "one indent per level" is a fact about the markup instead of an arithmetic
 * anybody has to keep right.
 *
 * The root's meter is `lg` and a nested one is `sm`. A card is about its root
 * epic; the ones inside it are what it is made of, and a page of equal bars
 * says nothing about which is which.
 */
function EpicRow({
  entry,
  statuses,
  top = false,
  parentProject,
}: {
  entry: PlanEntry;
  statuses: Status[];
  top?: boolean;
  /** The project of the epic this one is drawn inside, so a nested epic from
      another project can say which it is from. Absent on a root. */
  parentProject?: string;
}) {
  const { issue } = entry;
  const status = statuses.find((s) => s.id === issue.statusId);
  const elsewhere = parentProject !== undefined && parentProject !== issue.projectKey;
  const inherited = inheritedMark(issue, issue.projectKey);

  return (
    <div className={`hatch-plan-row${top ? ' top' : ''}`}>
      <div className="hatch-plan-head">
        {/* An ambition wears its tile; an epic keeps its plain row. */}
        {issue.type === 'ambition' && (
          <span className="hatch-type-pill-glyph">
            <TypeTile type="ambition" />
          </span>
        )}
        <Link to={`/issues/${entry.issue.key}`} className="hatch-plan-key">
          {entry.issue.key}
        </Link>
        {inherited && (
          <span className="hatch-plan-inherited text-muted" title={inherited.title}>
            {inherited.glyph}
          </span>
        )}
        {/* Only where the tree crosses a line: inside one project the key's own
            prefix already says it, and a chip on every row would be noise. */}
        {elsewhere && <span className="hatch-plan-project">{issue.projectKey}</span>}
        <span className="hatch-plan-title">{entry.issue.title}</span>
        {/* Its own column, which is not what the meter says. An epic sitting in
            the inbox with half its stories done is a thing worth seeing, and
            the bar below cannot say it. */}
        {status && <StatusPill status={status} />}
      </div>

      {/* A root drawn beside its parent's project, not inside it: the reader
          would otherwise take it for the top of its tree. Either the parent's
          key, where they may open it, or only the fact, where they may not. */}
      {top && issue.parentKey && (
        <Text tone="muted">
          Part of{' '}
          <Link to={`/issues/${issue.parentKey}`} className="hatch-plan-key">
            {issue.parentKey}
          </Link>
        </Text>
      )}
      {top && !issue.parentKey && issue.parentBeyondScope && (
        <Text tone="muted">Part of work outside your scope</Text>
      )}

      {issue.childBeyondScope && <Text tone="muted">More of this tree is outside your scope</Text>}

      {/* Renders nothing when there is nothing filed under it - see
          StatusMeter. An epic with no stories is at the start of its life, and
          an empty trough would read as stalled at zero. Likewise a leaf whose
          children the reader cannot see: its one bar would be the epic itself,
          and read as a whole tree of one. */}
      {!(issue.childBeyondScope && entry.isLeaf) && (
        <StatusMeter rollup={entry.rollup} statuses={statuses} size={top ? 'lg' : 'sm'} counts />
      )}

      {entry.children.length > 0 && (
        <div className="hatch-plan-nested">
          {entry.children.map((child) => (
            <EpicRow key={child.issue.key} entry={child} statuses={statuses} parentProject={issue.projectKey} />
          ))}
        </div>
      )}
    </div>
  );
}
