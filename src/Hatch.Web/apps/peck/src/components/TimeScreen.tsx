import { useEffect, useMemo, useState, type MouseEvent } from 'react';
// The subpath, never the `@hatch/ui` barrel: that one brings the board's components.
import { signInHref } from '@hatch/ui/signIn';
import { keep } from '../keep';
import type { RoundingStep, SessionsQuery, TimeNote, TimeSession } from '../keep/timeMonth';
import type { WorkOutcome } from '../keep/workSession';
import { hoursMinutes } from '../lib/clockTime';
import { outcomeSentence } from '../lib/clockWords';
import { formatTime } from '../lib/formatTime';
import { addDays, dayWords, daysOf, periodBefore, periodWords, thisMonth, type Period } from '../lib/reportPeriod';
import { isPlainClick } from '../lib/plainClick';
import { entriesByTime } from '../lib/noteList';
import { renderMarkdown } from '../lib/renderMarkdown';
import { newSessionPath, sessionPath, timePath } from '../lib/route';
import { dayAt, exactWords, groupByDay, hoursWords, hundredths, isLong, monthOf, namesMonth, roundedAwayFromExact, sessionsQuery, shortDate, totalHundredths } from '../lib/timeMonth';
import { useNow } from '../lib/useNow';
import { go, goBack, replace, useSearch } from '../lib/useRoute';
import { useSignal } from '../lib/useSignal';
import { useTimeMonth, type TimeState } from '../lib/useTimeMonth';
import { ClockInButton } from './ClockInButton';
import { PeckMark } from './PeckMark';
import { StatusStrip } from './StatusStrip';
import { TodoLineRow } from './TodoLineRow';

const ROUNDING_OPTIONS: readonly { step: RoundingStep; label: string }[] = [
  { step: 'none', label: 'Exact' },
  { step: 'quarter', label: 'Quarter hour' },
  { step: 'half', label: 'Half hour' },
];

/**
 * **Round hours**: a radio group of the three choices. The choice shows at once; the put follows, and once it
 * lands, `onChanged` rereads the month so every figure on the page comes from the step now in force, together.
 * With no signal the group is disabled, and a refusal shows Hatch's own sentence.
 */
export function RoundingControl({ step, onChanged }: { step: RoundingStep; onChanged: () => void }) {
  const online = useSignal();
  const [view, setView] = useState<{ chosen: RoundingStep; busy: boolean; sentence: string | null }>({ chosen: step, busy: false, sentence: null });

  async function choose(next: RoundingStep) {
    if (next === view.chosen || view.busy) return;
    setView({ chosen: next, busy: true, sentence: null });
    const outcome = await keep.setRounding(next).catch((): WorkOutcome => ({ kind: 'failed' }));
    if (outcome.kind === 'ok') {
      setView({ chosen: next, busy: false, sentence: null });
      onChanged();
    } else {
      setView({ chosen: step, busy: false, sentence: outcomeSentence('rounding', outcome) });
    }
  }

  return (
    <fieldset className="peck-rounding" disabled={!online || view.busy}>
      <legend className="peck-label">Round hours</legend>
      {ROUNDING_OPTIONS.map((option) => (
        <label key={option.step} className="peck-rounding-choice">
          <input type="radio" name="peck-rounding" value={option.step} checked={view.chosen === option.step} onChange={() => void choose(option.step)} />
          <span>{option.label}</span>
        </label>
      ))}
      {!online && (
        <p className="peck-rounding-sentence" role="alert">
          {outcomeSentence('rounding', { kind: 'needs-signal' })}
        </p>
      )}
      {online && view.sentence !== null && (
        <p className="peck-rounding-sentence" role="alert">
          {view.sentence}
        </p>
      )}
    </fieldset>
  );
}

/** The month after one: the first of the next. */
const monthAfter = (month: Period): Period => ({ kind: 'month', first: addDays(daysOf(month).last, 1) });

/** A month as the address holds it: `2026-11`. */
const monthKey = (month: Period): string => month.first.slice(0, 7);

/** A note's or a line's time: a clock time, with a date where it was not made on the day its session started. */
const noteLabelOf = (at: number, started: number, offsetMinutes: number): string =>
  dayAt(at, offsetMinutes) === dayAt(started, offsetMinutes) ? formatTime(at) : `${shortDate(at, offsetMinutes)} ${formatTime(at)}`;

/** One note: its time, a date where it was not made on the day its session started, and its text as markdown, folded where it is long. */
function SessionNote({ note, started, offsetMinutes }: { note: TimeNote; started: number; offsetMinutes: number }) {
  const [open, setOpen] = useState(false);
  // The same object while the text is the same: a fresh one may have React write the markup again, which drops a selection.
  const html = useMemo(() => ({ __html: renderMarkdown(note.text) }), [note.text]);
  const long = isLong(note.text);
  const label = noteLabelOf(note.at, started, offsetMinutes);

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
      {session.notes.length + session.lines.length > 0 && (
        <ol className="peck-time-notes">
          {entriesByTime(session.notes, session.lines).map((entry) =>
            entry.type === 'note' ? (
              <SessionNote key={entry.note.id} note={entry.note} started={session.startedAt} offsetMinutes={offsetMinutes} />
            ) : (
              <TodoLineRow
                key={entry.line.id}
                line={entry.line}
                label={noteLabelOf(entry.line.at, session.startedAt, offsetMinutes)}
                className="peck-time-note peck-todo-line"
              />
            ),
          )}
        </ol>
      )}
    </li>
  );
}

/**
 * **Add a session**: a link to the form that adds one after the fact. In the month being read it carries that month's
 * last day, so the person lands on a day of the month they were reading; in this month it carries none, and the form
 * opens on today. A link, so copy-link and open-in-new-tab still work; only a plain click opens the form in place.
 */
export function AddSessionLink({ month, now, className = '' }: { month: Period; now: Date; className?: string }) {
  const last = daysOf(month).last;
  const href = month.first >= thisMonth(now).first ? newSessionPath() : newSessionPath(last);

  return (
    <a
      className={`peck-button peck-button--quiet peck-time-add ${className}`.trim()}
      href={href}
      onClick={(event: MouseEvent<HTMLAnchorElement>) => {
        if (!isPlainClick(event)) return;
        event.preventDefault();
        go(href);
      }}
    >
      Add a session
    </a>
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
export function TimeBody({ sessions, query, month, now, rounding }: { sessions: readonly TimeSession[]; query: SessionsQuery; month: Period; now: Date; rounding: RoundingStep }) {
  if (sessions.length === 0) {
    return (
      <section className="peck-card peck-time-empty">
        <p>You kept no sessions in {periodWords(month, now)}.</p>
        <div className="peck-time-actions">
          <ClockInButton />
          <AddSessionLink month={month} now={now} />
        </div>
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
              <SessionItem key={session.id} session={session} offsetMinutes={query.offsetMinutes} now={now} rounding={rounding} />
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
  const { state, retry, refresh } = useTimeMonth(query);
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
            <>
              <p className="peck-time-total peck-count">
                {hoursWords(totalHundredths(state.sessions))} h · {state.sessions.length} {state.sessions.length === 1 ? 'session' : 'sessions'}
              </p>
              <RoundingControl step={state.rounding} onChanged={refresh} />
            </>
          )}
          <div className="peck-time-month" role="group" aria-label="Month">
            <button type="button" className="peck-time-step" aria-label={`Show ${periodWords(before, now)}`} onClick={() => choose(before)}>
              ‹
            </button>
            <button type="button" className="peck-time-step" aria-label={current ? 'No later month' : `Show ${periodWords(after, now)}`} disabled={current} onClick={() => choose(after)}>
              ›
            </button>
          </div>
          {!empty && (
            <div className="peck-time-actions">
              <ClockInButton className="peck-clock-in--masthead" />
              <AddSessionLink month={month} now={now} />
            </div>
          )}
        </div>
      </header>
      <StatusStrip />
      <main className="peck-page peck-time-page">
        {state.kind === 'ready' ? <TimeBody sessions={state.sessions} query={query} month={month} now={now} rounding={state.rounding} /> : <TimeWaiting state={state.kind} onRetry={retry} />}
      </main>
    </>
  );
}
