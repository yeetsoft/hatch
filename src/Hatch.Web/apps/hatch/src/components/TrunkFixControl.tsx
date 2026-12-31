import { trunkFixBlocked, hasTrunkFix, trunkFixSaid } from '../lib/trunkFix';
import type { AssigneeDirectory, Issue, Status } from '../types';

/**
 * The Fixes the trunk checkbox: whether this issue is the one named to fix its
 * project's failing trunk, and which trunk and checks that is.
 *
 * Ticked is what the issue's read says (`trunkFix`), never local state: a tick
 * calls `onChange` and the page re-reads, so the box shows what the server
 * kept. Ticked, it also says the trunk and the checks, for example
 * `main: build, test`.
 *
 * Unticked and refused by the server's own rules - an epic or ambition, a
 * work ticket with children, a
 * finished or deferred column, no failing trunk - it is disabled and its title
 * gives the reason. A ticked box is never disabled for those, so a finished
 * issue can be let go.
 *
 * Presentational and fetching nothing: a refusal lands in the page's own error
 * line in the server's own words.
 */
export function TrunkFixControl({
  issue,
  status,
  directory,
  busy = false,
  onChange,
}: {
  issue: Pick<Issue, 'key' | 'type' | 'projectKey' | 'trunkFix' | 'failingTrunks' | 'childKeys' | 'childBeyondScope'>;
  /** The column the issue is in, or undefined where it is not known. */
  status: Pick<Status, 'isTerminal' | 'isDeferred'> | undefined;
  /** Everybody who could own an issue, and who the caller is. Null while it is
      still loading. */
  directory: AssigneeDirectory | null;
  /** A save is already out: the box stays where it is and stops answering. */
  busy?: boolean;
  onChange: (on: boolean) => void;
}) {
  const ticked = hasTrunkFix(issue.trunkFix);
  const said = ticked ? trunkFixSaid(issue.trunkFix) : '';

  /* `kind === 'person'`: the write is closed to an API key and to a keyless
     runner, so one holding this page would be offered a box that could only be
     refused. It still gets the state, drawn as words rather than a dead box. */
  if (directory?.me?.kind !== 'person') {
    return (
      <span className={`hatch-trunkfix-said${ticked ? ' on' : ''}`}>
        {ticked ? `Fixes the trunk - ${said}` : 'Not fixing the trunk'}
      </span>
    );
  }

  const reason = trunkFixBlocked(issue, status);
  const label = `Fixes the trunk: ${ticked ? 'on' : 'off'}. Set ${issue.key}'s trunk fix`;

  return (
    <label className={`hatch-trunkfix${ticked ? ' on' : ''}`} title={reason ?? label}>
      <input
        type="checkbox"
        className="hatch-trunkfix-box"
        checked={ticked}
        disabled={busy || reason !== null}
        aria-busy={busy}
        aria-label={label}
        onChange={(event) => onChange(event.target.checked)}
      />
      {ticked && <span className="hatch-trunkfix-said on">{said}</span>}
    </label>
  );
}
