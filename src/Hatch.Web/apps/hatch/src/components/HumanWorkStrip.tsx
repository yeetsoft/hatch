import { Fragment, type ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { blockedReasons, isReadyHumanWork, readyReason, type BlockedReason } from '../lib/humanWorkState';
import type { Issue, IssueCard, Status } from '../types';
import { StatusPill } from './StatusPill';
import { TypeBadge } from './TypeBadge';

/* Whether a person can do this open human work now, and what it waits on if
   not. Drawn at the top of the issue page and at the head of the peek, in the
   words lib/humanWorkState.ts holds - nothing here writes a sentence of its own
   but the ready one, which is fixed.

   Draws nothing where the server sent no state: agent, local, done and
   deferred tickets. Deliberately not an IssueSection, so it cannot be folded:
   what a ticket waits on is not content to be hidden. */

const READY_LEAD = 'A person can do this now. No runner picks it up.';

/** A sentence with the key it names turned into a link. */
function sentence(reason: BlockedReason, onFollow?: () => void): ReactNode {
  const { text, from } = reason;
  const at = from === null ? -1 : text.indexOf(from);
  if (from === null || at < 0) return text;
  return (
    <>
      {text.slice(0, at)}
      <Link to={`/issues/${from}`} className="hatch-plan-key" onClick={onFollow}>
        {from}
      </Link>
      {text.slice(at + from.length)}
    </>
  );
}

function WaitedOnRow({
  issueKey,
  card,
  statuses,
  onFollow,
}: {
  issueKey: string;
  card: IssueCard | undefined;
  statuses: Status[];
  onFollow?: () => void;
}) {
  const status = statuses.find((s) => s.id === card?.statusId);
  return (
    <li className="hatch-progress-row">
      <Link to={`/issues/${issueKey}`} className="hatch-plan-key" onClick={onFollow}>
        {issueKey}
      </Link>
      {card && <TypeBadge type={card.type} />}
      <span className="hatch-progress-title">{card?.title ?? ''}</span>
      {card && isReadyHumanWork(card) && (
        <span className="hatch-human-chip" title={`${issueKey} is human work a person can do now`}>
          human work · ready
        </span>
      )}
      {status && <StatusPill status={status} />}
    </li>
  );
}

export function HumanWorkStrip({
  subject,
  cards,
  statuses,
  dependsOnKeys,
  compact = false,
  onFollow,
}: {
  subject: Issue | IssueCard;
  /** The cards the reader can see, for the rows of what it waits on. A key not
      in it draws as the key alone. */
  cards?: Map<string, IssueCard>;
  statuses: Status[];
  /** The issue's own dependencies, which the ready sentence counts. Unknown
      until the issue is read: the sentence is left out until then. */
  dependsOnKeys?: string[];
  /** One size down, for the peek. */
  compact?: boolean;
  /** Pressed on any link in the strip, so a dialog can close itself. */
  onFollow?: () => void;
}) {
  const state = subject.humanWorkState;
  if (state == null) return null;

  const size = compact ? ' hatch-humanstate--compact' : '';

  if (state.ready) {
    const why = dependsOnKeys === undefined ? null : readyReason({ humanWorkState: state, dependsOnKeys });
    return (
      <section className={`hatch-humanstate hatch-humanstate--ready${size}`} aria-label="Human work: ready">
        <div className="hatch-humanstate-head">
          <span className="hatch-humanstate-pill">
            <span aria-hidden="true">&#9670;</span> Ready
          </span>
          <span className="hatch-humanstate-lead">{READY_LEAD}</span>
        </div>
        {why !== null && <p className="hatch-humanstate-why">{why}</p>}
      </section>
    );
  }

  const reasons = blockedReasons(subject);
  const waits = reasons.find((r) => r.kind === 'waits');
  /* The link is to this ticket's own Depends on section, so it is drawn only
     where the edges are its own: not an ancestor's, named or not. The peek has
     no such section to go to. */
  const ownWaits =
    waits !== undefined && waits.from === null && !subject.fromBeyondScope?.includes('humanWorkWaitsOn');
  const showLink = ownWaits && !compact;

  const rows =
    waits === undefined ? null : (
      state.waitsOn.map((key) => (
        <WaitedOnRow key={key} issueKey={key} card={cards?.get(key)} statuses={statuses} onFollow={onFollow} />
      ))
    );
  const hasRows = rows !== null && rows.length > 0;

  const [lead, ...rest] = reasons;

  /* After the waits reason come its rows, and the withheld one with them. */
  const afterReason = (reason: BlockedReason, next: BlockedReason | undefined): ReactNode => {
    if (reason.kind !== 'waits' || !hasRows) return null;
    const beyondHere = next?.kind === 'beyond';
    return (
      <ul className="hatch-progress-list">
        {rows}
        {beyondHere && <li className="hatch-progress-row hatch-humanstate-beyond">{next.text}</li>}
      </ul>
    );
  };

  return (
    <section className={`hatch-humanstate hatch-humanstate--blocked${size}`} aria-label="Human work: blocked">
      <div className="hatch-humanstate-head">
        <span className="hatch-humanstate-pill">
          <span aria-hidden="true">&#9671;</span> Blocked
        </span>
        {lead && <span className="hatch-humanstate-lead">{sentence(lead, onFollow)}</span>}
        {showLink && (
          <a className="hatch-humanstate-link" href="#depends-on">
            Depends on &darr;
          </a>
        )}
      </div>
      {lead && afterReason(lead, rest[0])}
      {rest.map((reason, i) => {
        const before = i === 0 ? lead : rest[i - 1];
        /* The withheld row was drawn inside the list above it. */
        if (reason.kind === 'beyond' && before?.kind === 'waits' && hasRows) return null;
        return (
          <Fragment key={reason.kind}>
            <p className={`hatch-humanstate-reason${reason.kind === 'beyond' ? ' hatch-humanstate-beyond' : ''}`}>
              {sentence(reason, onFollow)}
            </p>
            {afterReason(reason, rest[i + 1])}
          </Fragment>
        );
      })}
    </section>
  );
}
