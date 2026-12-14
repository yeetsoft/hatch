import { useMemo, useState, type MouseEvent } from 'react';
import type { RoundingStep, TimeNote, TimeSession, TimeTicket } from '../keep/timeMonth';
import { hoursMinutes } from '../lib/clockTime';
import { formatTime } from '../lib/formatTime';
import { isPlainClick } from '../lib/plainClick';
import { renderNote } from '../lib/renderNote';
import { sessionPath } from '../lib/route';
import { dayAt, exactWords, hoursWords, hundredths, isLong, roundedAwayFromExact, shortDate } from '../lib/timeMonth';
import { go } from '../lib/useRoute';
import { SessionTickets } from './TicketChips';

/** One note: its time, a date where it was not made on the day its session started, and its text as markdown, folded where it is long. */
function SessionNote({ note, started, offsetMinutes, tickets }: { note: TimeNote; started: number; offsetMinutes: number; tickets: readonly TimeTicket[] }) {
  const [open, setOpen] = useState(false);
  // The same object while the text and the keys are the same: a fresh one may have React write the markup again, which drops a selection.
  const keys = tickets.map((ticket) => ticket.key).join(' ');
  // eslint-disable-next-line react-hooks/exhaustive-deps
  const html = useMemo(() => ({ __html: renderNote(note.text, tickets) }), [note.text, keys]);
  const long = isLong(note.text);
  const label = dayAt(note.at, offsetMinutes) === dayAt(started, offsetMinutes) ? formatTime(note.at) : `${shortDate(note.at, offsetMinutes)} ${formatTime(note.at)}`;

  return (
    <li className="peck-time-note">
      <time className="peck-note-time peck-count" dateTime={new Date(note.at).toISOString()}>
        {label}
      </time>
      <div className={`peck-markdown peck-note-text${long && !open ? ' peck-time-note-text--folded' : ''}`} dangerouslySetInnerHTML={html} />
      {long && (
        <button type="button" className="peck-time-fold" aria-expanded={open} onClick={() => setOpen(!open)}>
          {open ? 'Show less' : 'Show more'}
        </button>
      )}
    </li>
  );
}

/**
 * One session: when it ran and for how long, what it was for, and what was noted in it. A running one says
 * so, and is in no total. Where rounding moved the figure, its exact length shows beside it, as `2.50 h · 2:37`.
 */
export function SessionItem({ session, offsetMinutes, now, rounding }: { session: TimeSession; offsetMinutes: number; now: Date; rounding: RoundingStep }) {
  const start = formatTime(session.startedAt);
  const ended = session.endedAt;
  const end =
    ended === null ? null : dayAt(ended, offsetMinutes) === dayAt(session.startedAt, offsetMinutes) ? formatTime(ended) : `${shortDate(ended, offsetMinutes)} ${formatTime(ended)}`;
  const hours = ended === null ? null : hoursWords(hundredths(session));
  const href = sessionPath(session.id);
  const exact = ended !== null && session.seconds !== null && roundedAwayFromExact(session, rounding) ? exactWords(session.seconds) : null;

  return (
    <li className={`peck-time-session${ended === null ? ' peck-time-session--running' : ''}`}>
      <p className="peck-time-line peck-count">
        {/* A link, so copy-link and open-in-new-tab still work; only a plain click opens the page in place. */}
        <a
          className="peck-time-open"
          href={href}
          onClick={(event: MouseEvent<HTMLAnchorElement>) => {
            if (!isPlainClick(event)) return;
            event.preventDefault();
            go(href);
          }}
        >
          {ended === null ? (
            <>
              {start} · <strong className="peck-time-running">Running · {hoursMinutes(now.getTime() - session.startedAt)} so far</strong>
            </>
          ) : (
            `${start}–${end} · ${hours} h${exact !== null ? ` · ${exact}` : ''}`
          )}
        </a>
      </p>
      {session.purpose !== null && session.purpose !== '' && <p className="peck-time-purpose">{session.purpose}</p>}
      <SessionTickets tickets={session.tickets} />
      {session.notes.length > 0 && (
        <ol className="peck-time-notes">
          {session.notes.map((note) => (
            <SessionNote key={note.id} note={note} started={session.startedAt} offsetMinutes={offsetMinutes} tickets={session.tickets} />
          ))}
        </ol>
      )}
    </li>
  );
}
