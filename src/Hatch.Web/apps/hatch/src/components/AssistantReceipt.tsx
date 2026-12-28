import { Link } from 'react-router-dom';
import type { Touched } from '../lib/conversationLines';
import type { ConversationReceipt, IssueType } from '../types';
import { TypeBadge } from './TypeBadge';

/**
 * One thing the agent did to the board, drawn from the board's own record of it:
 * the verb, the ticket's type, its key as a link, and its title. Nothing here is
 * read from what the agent said.
 */
export function AssistantReceipt({ receipt }: { receipt: ConversationReceipt }) {
  return (
    <li className="hatch-assistant-receipt">
      <span className="hatch-assistant-receipt__verb">{receipt.verb}</span>
      <TypeBadge type={receipt.type as IssueType} />
      <Link className="hatch-assistant-receipt__key" to={`/issues/${receipt.issueKey}`}>
        {receipt.issueKey}
      </Link>
      <span className="hatch-assistant-receipt__title">{receipt.title}</span>
    </li>
  );
}

/** The page's right column: each ticket the conversation touched, once, and what was last done to it. */
export function TicketsTouched({ touched }: { touched: readonly Touched[] }) {
  if (touched.length === 0) return null;

  return (
    <section className="hatch-assistant-card" aria-label="Tickets it touched">
      <h3>Tickets it touched</h3>
      <ul className="hatch-assistant-touched">
        {touched.map((entry) => (
          <li key={entry.issueKey} className="hatch-assistant-touched__row">
            <Link className="hatch-assistant-receipt__key" to={`/issues/${entry.issueKey}`}>
              {entry.issueKey}
            </Link>
            <span className="hatch-assistant-touched__title">{entry.title}</span>
            <span className="hatch-assistant-touched__verb">{entry.verb}</span>
          </li>
        ))}
      </ul>
    </section>
  );
}
