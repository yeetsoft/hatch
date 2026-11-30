import { useState } from 'react';
import { Link } from 'react-router-dom';
import { Card, EmptyState, Field } from '@hatch/ui';
import { AmbitionPresses } from './AmbitionPresses';
import { preApprovalWord } from '../lib/preApproval';
import { scopedPath } from '../lib/scope';
import { wipLimitDraft, wipLimitHint, wipLimitLabel, wipLimitPlaceholder, wipLimitRequest } from '../lib/wip';
import type { AmbitionRow, AmbitionStage, Issue, Project } from '../types';

/** A stage as it is drawn: `budget spent` reads "Budget spent". Shared with
    `AmbitionsPage`'s row, so a stage reads the same word everywhere. */
export function stageWord(stage: AmbitionStage): string {
  return stage.charAt(0).toUpperCase() + stage.slice(1);
}

/** An ambition's stage as a pill - the Ambitions row's own drawing, so this
    page and that row can never disagree about what a stage looks like. */
export function StagePill({ stage }: { stage: AmbitionStage }) {
  return <span className={`hatch-stage-pill hatch-stage-${stage.replace(/ /g, '-')}`}>{stageWord(stage)}</span>;
}

/** What a bar counts: an ambition's row has these, and so do the report's totals. */
export type CapabilityCounts = Pick<AmbitionRow, 'holds' | 'inFlight' | 'waitsOnPerson' | 'notStarted'>;

/** The four counts of a bar, in the order they are drawn, each with the words
    the legend and the `aria-label` use: the board's own (`label`), and the
    client's (`client`), who is not told about the board's columns. */
export const SEGMENTS = [
  { count: (r: CapabilityCounts) => r.holds, label: 'hold', client: 'delivered', cls: 'holds' },
  { count: (r: CapabilityCounts) => r.inFlight, label: 'in flight', client: 'in progress', cls: 'in-flight' },
  {
    count: (r: CapabilityCounts) => r.waitsOnPerson,
    label: 'waiting on a person',
    client: 'waiting on a decision',
    cls: 'waiting',
  },
  { count: (r: CapabilityCounts) => r.notStarted, label: 'not started', client: 'not started', cls: 'not-started' },
] as const;

/** Capabilities as a bar and its legend - the Ambitions row's own drawing, so a
    row there, this page's header and the report can never disagree about what
    a given count looks like.

    `reader` picks the words: the board's (the default) or the client's.
    `listAll` puts all four in the legend, zeros too, and never says there is
    nothing to draw: the report's figure is the whole scope, and an empty bar
    is still its answer. `legend={false}` is the bar alone, empty or not, for a
    report lane, which says its count in words beside it. */
export function CapabilityBar({
  counts,
  reader = 'team',
  listAll = false,
  legend = true,
}: {
  counts: CapabilityCounts;
  reader?: 'client' | 'team';
  listAll?: boolean;
  legend?: boolean;
}) {
  const word = (s: (typeof SEGMENTS)[number]) => (reader === 'client' ? s.client : s.label);
  const all = SEGMENTS.map((s) => ({ ...s, n: s.count(counts), word: word(s) }));
  const drawn = all.filter((s) => s.n > 0);

  if (legend && !listAll && drawn.length === 0) return <EmptyState message="This ambition has no capabilities yet." />;

  return (
    <>
      {/* Widths are the counts in proportion: flex-grow carries the count and
          flex-basis is zero, so nothing is summed here. */}
      <div
        className="hatch-ambition-bar"
        role="img"
        aria-label={all.map((s) => `${s.n} ${s.word}`).join(', ')}
      >
        {drawn.map((s) => (
          <span key={s.cls} className={`hatch-ambition-segment hatch-ambition-${s.cls}`} style={{ flexGrow: s.n }} />
        ))}
      </div>
      {legend && (
        <ul className="hatch-ambition-legend">
          {(listAll ? all : drawn).map((s) => (
            <li key={s.cls}>
              <span className={`hatch-ambition-swatch hatch-ambition-${s.cls}`} aria-hidden="true" />
              {s.n} {s.word}
            </li>
          ))}
        </ul>
      )}
    </>
  );
}

/** The line an ambition's own page opens with: a way back to the Ambitions
    page, under the tab's own scope. */
export function AmbitionCrumb({ title, scopeKeys }: { title: string; scopeKeys: string[] }) {
  return (
    <p className="hatch-ambition-crumb">
      <Link to={scopedPath('/ambitions', scopeKeys)}>Ambitions</Link> / {title}
    </p>
  );
}

/** How many epics run at once, editable right where it is read - blur-commit,
    re-synced when the value changes underneath, the way `WipLimitField` on
    the issue page is. Saved through the same `onSetLimit`. */
function EpicsAtOnceField({ limit, onSetLimit }: { limit: number | null; onSetLimit: (limit: string) => void }) {
  const [draft, setDraft] = useState(wipLimitDraft(limit));
  const [known, setKnown] = useState(limit);

  if (limit !== known) {
    setKnown(limit);
    setDraft(wipLimitDraft(limit));
  }

  return (
    <Field label={wipLimitLabel('ambition')} hint={wipLimitHint('ambition')} as="div">
      <input
        inputMode="numeric"
        value={draft}
        placeholder={wipLimitPlaceholder('ambition')}
        onChange={(e) => setDraft(e.target.value)}
        onBlur={() => {
          const next = wipLimitRequest(draft);
          if (next !== wipLimitDraft(limit)) onSetLimit(next);
        }}
      />
    </Field>
  );
}

/**
 * An ambition's own page opens with this, right after Details: the stage
 * HA-2843 computed for it, drawn the same word and sentence the Ambitions
 * row shows, its capability bar and legend, and a row of facts - the
 * project, how many epics run at once (the one control here), how many
 * passes have run, and the pre-approval level.
 *
 * `row` is read once, narrowed to this one key (`GET /api/ambitions?key=`),
 * so the stage this page draws can never disagree with what the Ambitions
 * page shows for the same ambition - see `AmbitionsController`. `row` is
 * null while that read is still in flight; `rowError` says why it never
 * arrived, and the facts below it still draw from `issue`.
 *
 * Shape it and Start it - see HA-2845 - sit under the stage sentence, drawn
 * by `AmbitionPresses` from the same `row`. `onMoved` is the reload this
 * page already does for everything else; a move repaints the whole header
 * from the next read rather than this component guessing the new stage.
 */
export function AmbitionHeader({
  issue,
  row,
  rowError,
  project,
  passCount,
  onSetLimit,
  onMoved,
}: {
  issue: Issue;
  row: AmbitionRow | null;
  rowError: string | null;
  project: Project | null;
  passCount: number | null;
  onSetLimit: (limit: string) => void;
  onMoved: () => void;
}) {
  return (
    <Card className="hatch-ambition-header">
      {rowError ? (
        <p className="text-danger">{rowError}</p>
      ) : (
        row && (
          <>
            <div className="hatch-ambition-header-stage">
              <StagePill stage={row.stage} />
              <p className="hatch-ambition-why">{row.stageWhy}</p>
              <AmbitionPresses row={row} onMoved={onMoved} />
            </div>
            <CapabilityBar counts={row} />
          </>
        )
      )}

      <div className="hatch-ambition-header-facts">
        <Field label="Project" as="div">
          {project?.key ?? issue.projectKey}
        </Field>
        <EpicsAtOnceField limit={issue.wipLimit} onSetLimit={onSetLimit} />
        {passCount !== null && (
          <Field label="Passes" as="div">
            {passCount} {passCount === 1 ? 'pass' : 'passes'} so far
          </Field>
        )}
        <Field label="Pre-approval" as="div">
          {preApprovalWord(issue.preApproval)}
        </Field>
      </div>
    </Card>
  );
}
