import { useEffect, useMemo, useState } from 'react';
// The subpath, never the `@hatch/ui` barrel: that one brings the board's components.
import { signInHref } from '@hatch/ui/signIn';
import type { SessionsQuery, TimeNote, TimeSession } from '../keep/timeMonth';
import { hoursMinutes } from '../lib/clockTime';
import { formatTime } from '../lib/formatTime';
import { addDays, dayWords, daysOf, periodBefore, periodWords, thisMonth, type Period } from '../lib/reportPeriod';
import { renderMarkdown } from '../lib/renderMarkdown';
import { timePath } from '../lib/route';
import { dayAt, groupByDay, hoursWords, isLong, monthOf, namesMonth, sessionsQuery, shortDate, totalHundredths } from '../lib/timeMonth';
import { useNow } from '../lib/useNow';
import { goBack, replace, useSearch } from '../lib/useRoute';
import { useTimeMonth, type TimeState } from '../lib/useTimeMonth';
import { ClockInButton } from './ClockInButton';
import { PeckMark } from './PeckMark';
import { StatusStrip } from './StatusStrip';

/** The month after one: the first of the next. */
const monthAfter = (month: Period): Period => ({ kind: 'month', first: addDays(daysOf(month).last, 1) });

/** A month as the address holds it: `2026-11`. */
const monthKey = (month: Period): string => month.first.slice(0, 7);

/** One note: its time, a date where it was not made on the day its session started, and its text as markdown, folded where it is long. */
function SessionNote({ note, started, offsetMinutes }: { note: TimeNote; started: number; offsetMinutes: number }) {
  const [open, setOpen] = useState(false);
  // The same object while the text is the same: a fresh one may have React write the markup again, which drops a selection.
  const html = useMemo(() => ({ __html: renderMarkdown(note.text) }), [note.text]);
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

/** One session: when it ran and for how long, what it was for, and what was noted in it. A running one says so, and is in no total. */
export function SessionItem({ session, offsetMinutes, now }: { session: TimeSession; offsetMinutes: number; now: Date }) {
  const start = formatTime(session.startedAt);
  const ended = session.endedAt;
  const end =
    ended === null ? null : dayAt(ended, offsetMinutes) === dayAt(session.startedAt, offsetMinutes) ? formatTime(ended) : `${shortDate(ended, offsetMinutes)} ${formatTime(ended)}`;
  const hours = ended === null ? null : hoursWords(totalHundredths([session]));

  return (
    <li className={`peck-time-session${ended === null ? ' peck-time-session--running' : ''}`}>
      <p className="peck-time-line peck-count">
        {ended === null ? (
          <>
            {start} · <strong className="peck-time-running">Running · {hoursMinutes(now.getTime() - session.startedAt)} so far</strong>
          </>
        ) : (
          `${start}–${end} · ${hours} h`
        )}
      </p>
      {session.purpose !== null && session.purpose !== '' && <p className="peck-time-purpose">{session.purpose}</p>}
      {session.notes.length > 0 && (
        <ol className="peck-time-notes">
          {session.notes.map((note) => (
            <SessionNote key={note.id} note={note} started={session.startedAt} offsetMinutes={offsetMinutes} />
          ))}
        </ol>
      )}
    </li>
  );
}

/** What the page says where it has no sessions to draw. */
export function TimeWaiting({ state, onRetry }: { state: Exclude<TimeState['kind'], 'ready'>; onRetry: () => void }) {
  if (state === 'loading') {
    return (
      <p className="peck-time-waiting" role="status">
        Reading your time…
      </p>
    );
  }
  if (state === 'signed-out') {
    return (
      <>
        <p className="peck-time-waiting" role="alert">
          Sign in to read your time.
        </p>
        <a className="peck-button" href={signInHref()}>
          Sign in
        </a>
      </>
    );
  }
  return (
    <>
      <p className="peck-time-waiting" role="alert">
        {state === 'no-signal' ? 'Time needs signal. It reads again when signal returns.' : 'Couldn’t read your time.'}
      </p>
      <button type="button" className="peck-button" onClick={onRetry}>
        Try again
      </button>
    </>
  );
}

/** The month's sessions grouped by the day they started, newest day first, each day headed by its date and its hours. */
export function TimeBody({ sessions, query, month, now }: { sessions: readonly TimeSession[]; query: SessionsQuery; month: Period; now: Date }) {
  if (sessions.length === 0) {
    return (
      <section className="peck-card peck-time-empty">
        <p>You kept no sessions in {periodWords(month, now)}.</p>
        <ClockInButton />
      </section>
    );
  }

  return (
    <>
      {groupByDay(sessions, query.offsetMinutes).map((day) => (
        <section key={day.day} className="peck-time-day" aria-label={dayWords(day.day, now)}>
          <h2 className="peck-time-day-head">
            <span>{dayWords(day.day, now)}</span>
            <span className="peck-count">{hoursWords(day.hundredths)} h</span>
          </h2>
          <ol className="peck-time-sessions">
            {day.sessions.map((session) => (
              <SessionItem key={session.id} session={session} offsetMinutes={query.offsetMinutes} now={now} />
            ))}
          </ol>
        </section>
      ))}
    </>
  );
}

/**
 * `/peck/time`: the person's own work sessions a month at a time, from Hatch, so it needs signal. The month is the
 * address's `?month=2026-11`, this one where it names none. Past months are a control away; the next is shut on this
 * month, as no session starts in the future.
 */
export function TimeScreen() {
  const search = useSearch();
  const now = useNow();
  const month = monthOf(search, now);
  const query = sessionsQuery(month);
  const { state, retry } = useTimeMonth(query);
  const choose = (chosen: Period) => replace(timePath(monthKey(chosen)));
  const before = periodBefore(month) as Period;
  const after = monthAfter(month);
  const current = month.first >= thisMonth(now).first;
  const empty = state.kind === 'ready' && state.sessions.length === 0;

  // An address that names no month is given this one, so a link copied from here always keeps it.
  const unnamed = !namesMonth(search);
  useEffect(() => {
    if (unnamed) choose(month);
    // Once for an address that names none; `month` and `choose` are fresh every render.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [unnamed]);

  return (
    <>
      <header className="peck-masthead peck-time-masthead">
        <div className="peck-time-masthead-inner">
          <div className="peck-time-masthead-top">
            <button type="button" className="peck-todo-back" onClick={() => goBack('/peck/')}>
              ‹ Back
            </button>
            <PeckMark className="peck-mark" size={20} />
            <p className="peck-list-masthead-name">Time</p>
          </div>
          <h1>{periodWords(month, now)}</h1>
          {state.kind === 'ready' && (
            <p className="peck-time-total peck-count">
              {hoursWords(totalHundredths(state.sessions))} h · {state.sessions.length} {state.sessions.length === 1 ? 'session' : 'sessions'}
            </p>
          )}
          <div className="peck-time-month" role="group" aria-label="Month">
            <button type="button" className="peck-time-step" aria-label={`Show ${periodWords(before, now)}`} onClick={() => choose(before)}>
              ‹
            </button>
            <button type="button" className="peck-time-step" aria-label={current ? 'No later month' : `Show ${periodWords(after, now)}`} disabled={current} onClick={() => choose(after)}>
              ›
            </button>
          </div>
          {!empty && <ClockInButton className="peck-clock-in--masthead" />}
        </div>
      </header>
      <StatusStrip />
      <main className="peck-page peck-time-page">
        {state.kind === 'ready' ? <TimeBody sessions={state.sessions} query={query} month={month} now={now} /> : <TimeWaiting state={state.kind} onRetry={retry} />}
      </main>
    </>
  );
}
