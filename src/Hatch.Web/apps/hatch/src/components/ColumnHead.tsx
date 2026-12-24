import { Link } from 'react-router-dom';
import { ColumnMark, LockIcon, type FlowRole } from '@hatch/ui';
import { StatusDot } from './StatusPill';
import { doneHorizonPhrase } from '../lib/doneHorizon';
import { statusPath } from '../lib/search';
import type { Status } from '../types';

/** Why a protected column's lock mark says what it says - the same sentence
    moveBlocked's approval-gate branch returns, written here as a second
    literal rather than shared: this is a static display fact about the
    column, not a move-permission check, and askingWords already recomputes
    its own sentence locally rather than sharing one. */
const LOCK_REASON = 'Only an owner or approver may move work in here';

/**
 * The row every column head draws, whether it is `Column`'s `<header>` or
 * `PhoneColumn`'s `<summary>`: the dot (on a winter holiday, the flow icon
 * `flow` names, where it names one), the name, the count, the lock mark
 * where the column is protected, and the asking badge. Pulled out so it can
 * be tested with `renderToStaticMarkup` alone - `Column` and `PhoneColumn`
 * both sit inside dnd-kit's tree, and apps/hatch's vitest has no jsdom.
 */
export function ColumnHead({
  status,
  count,
  asking,
  doneHorizonHours,
  flow,
}: {
  status: Status;
  count: number;
  asking: number;
  doneHorizonHours: number | null;
  /** The column's part in the flow, where it has one: the look's icon stands where the dot does. */
  flow?: FlowRole;
}) {
  const askingWords = `${asking} card${asking === 1 ? '' : 's'} waiting on an answer`;

  return (
    <>
      {flow ? <ColumnMark role={flow} fallback={<StatusDot status={status} />} /> : <StatusDot status={status} />}
      {status.runnerTags.length > 0 ? (
        <span className="hatch-column-title">
          <span className="hatch-column-name">{status.name}</span>
          <span className="hatch-column-tags" title="Runner tags this column requires">
            {status.runnerTags.join(', ')}
          </span>
        </span>
      ) : (
        <span className="hatch-column-name">{status.name}</span>
      )}
      <span className="hatch-column-count">{count}</span>
      {status.isTerminal && doneHorizonHours !== null && (
        <Link
          className="hatch-column-horizon"
          to={statusPath(status.id)}
          title="Search everything that has closed here"
        >
          last {doneHorizonPhrase(doneHorizonHours)}
        </Link>
      )}
      {status.isProtected && (
        <span className="hatch-column-lock" role="img" aria-label={LOCK_REASON} title={LOCK_REASON}>
          <LockIcon className="hatch-column-lock-glyph" />
        </span>
      )}
      {asking > 0 && (
        <span className="hatch-column-asking" role="img" aria-label={askingWords} title={askingWords}>
          ?{asking}
        </span>
      )}
    </>
  );
}
