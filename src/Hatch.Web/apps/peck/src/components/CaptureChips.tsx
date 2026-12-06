import { dueWords } from '../lib/dueWords';
import type { Reading } from '../lib/readLine';
import { Avatar } from './Avatar';

/** Whether a reading sets any field a chip would show. */
export const hasChips = (read: Reading): boolean => Boolean(read.askedBy || read.assignee || read.today || read.needsTicket || read.dueAt);

/**
 * The fields the line being typed sets, one chip each, under the bar: the asker
 * with their colour, `→` who does it, `! today`, `# ticket` and `^` the due
 * date. They wrap rather than scroll. Nothing is drawn for a line that sets
 * nothing. `now` is the moment the due date is said against.
 */
export function CaptureChips({ read, now }: { read: Reading; now: Date }) {
  if (!hasChips(read)) return null;
  return (
    <ul className="peck-capture-chips" aria-label="Set by this line">
      {read.askedBy && (
        <li className="peck-chip peck-capture-chip">
          <span className="peck-capture-mark" aria-hidden="true">
            @
          </span>
          <Avatar name={read.askedBy.name} small showName />
          <span className="peck-sr-only"> asked</span>
        </li>
      )}
      {read.assignee && (
        <li className="peck-chip peck-capture-chip">
          <span className="peck-capture-mark" aria-hidden="true">
            →
          </span>
          <span className="peck-capture-chip-name">{read.assignee.name}</span>
          <span className="peck-sr-only"> does it</span>
        </li>
      )}
      {read.today && (
        <li className="peck-chip peck-capture-chip">
          <span className="peck-capture-mark" aria-hidden="true">
            !
          </span>
          today
        </li>
      )}
      {read.needsTicket && (
        <li className="peck-chip peck-capture-chip">
          <span className="peck-capture-mark" aria-hidden="true">
            #
          </span>
          ticket
        </li>
      )}
      {read.dueAt && (
        <li className="peck-chip peck-capture-chip">
          <span className="peck-capture-mark" aria-hidden="true">
            ^
          </span>
          {dueWords(read.dueAt, now)}
          <span className="peck-sr-only"> due</span>
        </li>
      )}
    </ul>
  );
}
