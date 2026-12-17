import { Button, Field } from '@hatch/ui';
import { feedWaitsForPerson, type ProjectDraft } from '../lib/projectDraft';
import type { Status } from '../types';

type FeedFields = Pick<ProjectDraft, 'feedFloor' | 'feedBatchSize' | 'feedColumnIds' | 'feedBrief' | 'feedDailyLimit'>;

/**
 * An owner's controls for the feed: how many epics it keeps waiting, and how it
 * fills them. A blank floor is no feed, and the server ignores every other field
 * then, so the rest are disabled until a floor is typed.
 */
export function ProjectFeedControls({
  draft,
  columns,
  suggested,
  onChange,
}: {
  draft: Pick<ProjectDraft, 'noCodeCloses'> & FeedFields;
  /** The columns a feed may count, in board order. */
  columns: Status[];
  /** The columns the board's shape suggests, as ids. */
  suggested: number[];
  onChange: (patch: Partial<FeedFields>) => void;
}) {
  const off = draft.feedFloor.trim() === '';
  const named = suggested.map((id) => columns.find((c) => c.id === id)?.name).filter((n): n is string => !!n);
  const toggle = (id: number, on: boolean) =>
    onChange({ feedColumnIds: on ? [...draft.feedColumnIds, id] : draft.feedColumnIds.filter((c) => c !== id) });
  return (
    <>
      <div className="hatch-inline-form">
        <label>
          Keeps at least{' '}
          <input inputMode="numeric" value={draft.feedFloor} onChange={(e) => onChange({ feedFloor: e.target.value })} /> epics
          waiting
        </label>
        <label>
          Asks for{' '}
          <input
            inputMode="numeric"
            value={draft.feedBatchSize}
            disabled={off}
            onChange={(e) => onChange({ feedBatchSize: e.target.value })}
          />{' '}
          ideas at a time
        </label>
        <label>
          At most{' '}
          <input
            inputMode="numeric"
            value={draft.feedDailyLimit}
            disabled={off}
            onChange={(e) => onChange({ feedDailyLimit: e.target.value })}
          />{' '}
          brainstorms a day
        </label>
      </div>
      <p className="hatch-section-hint text-muted">Blank turns the feed off. It counts the epics in the columns ticked here.</p>
      <fieldset className="hatch-inline-form" disabled={off}>
        <legend>Columns the feed counts</legend>
        {columns.map((c) => (
          <label key={c.id}>
            <input type="checkbox" checked={draft.feedColumnIds.includes(c.id)} onChange={(e) => toggle(c.id, e.target.checked)} />
            {c.name}
          </label>
        ))}
      </fieldset>
      {!off && draft.feedColumnIds.length === 0 && named.length > 0 && (
        <p className="hatch-section-hint text-muted">
          Suggested columns: {named.join(', ')}.{' '}
          <Button onClick={() => onChange({ feedColumnIds: [...suggested].sort((a, b) => a - b) })}>
            Tick them
          </Button>
        </p>
      )}
      <Field label="What the feed should file about">
        <textarea
          rows={3}
          maxLength={4000}
          value={draft.feedBrief}
          disabled={off}
          onChange={(e) => onChange({ feedBrief: e.target.value })}
        />
      </Field>
      {feedWaitsForPerson(draft) && (
        <p className="hatch-section-hint text-muted">
          Each brainstorm will wait in review for a person to close it. Turn on <em>A no-code declaration closes the ticket</em>,
          below, and it closes itself.
        </p>
      )}
    </>
  );
}
