import { useState, type MouseEvent } from 'react';
import type { ClientReport as Answer, DeliveredGroup } from '../lib/clientReport';
import { isPlainClick } from '../lib/plainClick';
import { todoPath } from '../lib/route';
import { go } from '../lib/useRoute';
import { ticketHref } from './TicketChips';

/** How many todos a group shows before it is asked for the rest. */
export const LINES_SHOWN = 3;

function Group({ group, listKey, paper }: { group: DeliveredGroup; listKey: string; paper?: boolean }) {
  const [all, setAll] = useState(false);
  const rest = group.todos.length - LINES_SHOWN;
  const shown = paper ? group.todos : all ? group.todos : group.todos.slice(0, LINES_SHOWN);
  return (
    <section className="peck-client-group">
      <h3 className="peck-client-group-heading">{group.heading}</h3>
      <ul className="peck-report-rows">
        {shown.map((todo) =>
          paper ? (
            <li key={todo.key}>
              <span className="peck-report-row-title peck-client-title">{todo.title}</span>
            </li>
          ) : (
            <li key={todo.key}>
              <a
                className="peck-report-row"
                href={todoPath(listKey, todo.key)}
                // The scroll is not remembered, as in the report's other lines.
                onClick={(event: MouseEvent<HTMLAnchorElement>) => {
                  if (!isPlainClick(event)) return;
                  event.preventDefault();
                  go(todoPath(listKey, todo.key));
                }}
              >
                <span className="peck-report-row-title peck-client-title">{todo.title}</span>
              </a>
            </li>
          ),
        )}
      </ul>
      {!paper && rest > 0 && (
        <button type="button" className="peck-report-more" aria-expanded={all} onClick={() => setAll(!all)}>
          {all ? 'Show fewer' : `Show ${rest} more`}
        </button>
      )}
    </section>
  );
}

/**
 * The client's version, drawn from `clientReport`'s answer alone: it decides nothing of its own.
 * `paper` is the print view's: every todo is shown, with no link, no "Show more" and no "Show
 * fewer", and a shipped ticket is plain text rather than a link to the board.
 */
export function ClientReport({ answer, listKey, paper }: { answer: Answer; listKey: string; paper?: boolean }) {
  const { shipped } = answer;
  return (
    <div className="peck-client-report">
      <div className="peck-client-sentences">
        {answer.sentences.map((sentence) => (
          <p key={sentence}>{sentence}</p>
        ))}
      </div>
      {answer.delivered.length > 0 && (
        <section className="peck-report-card peck-client-section" aria-labelledby="peck-client-delivered">
          <h2 className="peck-report-heading" id="peck-client-delivered">
            Delivered
          </h2>
          {answer.delivered.map((group) => (
            <Group key={group.heading} group={group} listKey={listKey} paper={paper} />
          ))}
        </section>
      )}
      {shipped && (
        <section className="peck-report-card peck-client-section" aria-labelledby="peck-client-shipped">
          <h2 className="peck-report-heading" id="peck-client-shipped">
            Shipped by engineering
          </h2>
          {shipped.line !== null ? (
            <p className="peck-client-line">{shipped.line}</p>
          ) : (
            <>
              <ul className="peck-report-rows" aria-label="Shipped">
                {shipped.named.map((ticket) =>
                  paper ? (
                    <li key={ticket.key}>
                      <span className="peck-report-row">
                        <span className="peck-count">{ticket.key}</span>
                        <span className="peck-report-row-title peck-client-title">{ticket.title}</span>
                      </span>
                    </li>
                  ) : (
                    <li key={ticket.key}>
                      <a className="peck-report-row" href={ticketHref(ticket.key)} target="_blank" rel="noopener noreferrer">
                        <span className="peck-count">{ticket.key}</span>
                        <span className="peck-report-row-title peck-client-title">{ticket.title}</span>
                      </a>
                    </li>
                  ),
                )}
              </ul>
              {shipped.more > 0 && <p className="peck-client-line">{`and ${shipped.more} more`}</p>}
            </>
          )}
        </section>
      )}
    </div>
  );
}
