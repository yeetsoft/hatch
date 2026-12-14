import { useRef, useState, type KeyboardEvent, type MouseEvent, type ReactNode } from 'react';
import type { RoundingStep, TimeSession } from '../keep/timeMonth';
import { formatTime } from '../lib/formatTime';
import { isPlainClick } from '../lib/plainClick';
import { monthName, spokenDayWords, today, type Period } from '../lib/reportPeriod';
import { newSessionPath, sessionPath, timePath } from '../lib/route';
import { calendarDays, calendarWeeks, daySummary, moveDay, type CalendarDay } from '../lib/timeCalendar';
import { hoursWords, hundredths } from '../lib/timeMonth';
import { go } from '../lib/useRoute';
import { SessionItem } from './SessionItem';

/** The sessions a wide day names before it says how many more there are. */
export const SHOWN = 3;

const HEADINGS = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];

/** The day of the month as a number, without its leading zero. */
const dateOf = (day: string): string => String(Number(day.slice(8, 10)));

/** A link that opens in place on a plain click, and otherwise is the browser's own: copy-link and open-in-new-tab still work. */
function CalendarLink({ href, className, label, tabIndex, children }: { href: string; className: string; label?: string; tabIndex: number; children: ReactNode }) {
  return (
    <a
      className={className}
      href={href}
      aria-label={label}
      tabIndex={tabIndex}
      onClick={(event: MouseEvent<HTMLAnchorElement>) => {
        if (!isPlainClick(event)) return;
        event.preventDefault();
        go(href);
      }}
    >
      {children}
    </a>
  );
}

/** A session on a wide day: its start, then its hours, or the word Running. The running one has a dashed border as well. */
function DaySession({ session, tabIndex }: { session: TimeSession; tabIndex: number }) {
  const running = session.endedAt === null;
  return (
    <li>
      <CalendarLink href={sessionPath(session.id)} className={`peck-cal-session${running ? ' peck-cal-session--running' : ''}`} tabIndex={tabIndex}>
        {formatTime(session.startedAt)} · {running ? <strong>Running</strong> : `${hoursWords(hundredths(session))} h`}
      </CalendarLink>
    </li>
  );
}

/** What fills a day, wide: its number, its first sessions, how many more, its total and Add. */
function WideDay({ day, held, month, now, tabIndex }: { day: string; held: CalendarDay | undefined; month: Period; now: Date; tabIndex: number }) {
  const sessions = held?.sessions ?? [];
  const hidden = sessions.length - SHOWN;
  const words = spokenDayWords(day, now);
  const isToday = day === today(now);

  return (
    <>
      <p className="peck-cal-number">
        <span>{dateOf(day)}</span>
        {isToday && <strong className="peck-cal-today">Today</strong>}
      </p>
      {sessions.length > 0 && (
        <ul className="peck-cal-sessions">
          {sessions.slice(0, SHOWN).map((session) => (
            <DaySession key={session.id} session={session} tabIndex={tabIndex} />
          ))}
        </ul>
      )}
      {hidden > 0 && (
        <CalendarLink href={timePath(month.first.slice(0, 7), { day })} className="peck-cal-more" label={`+${hidden} more on ${words}`} tabIndex={tabIndex}>
          +{hidden} more
        </CalendarLink>
      )}
      {held !== undefined && <p className="peck-cal-total peck-count">{hoursWords(held.hundredths)} h</p>}
      {day <= today(now) && (
        <CalendarLink href={newSessionPath(day)} className="peck-cal-add" label={`Add a session on ${words}`} tabIndex={tabIndex}>
          Add
        </CalendarLink>
      )}
    </>
  );
}

/** What fills a day, narrow: its number, how many sessions it has, and its total. Nothing here is a link: the day is the control. */
function NarrowDay({ day, held, now }: { day: string; held: CalendarDay | undefined; now: Date }) {
  return (
    <>
      <p className={`peck-cal-number${day === today(now) ? ' peck-cal-number--today' : ''}`}>
        <span>{dateOf(day)}</span>
      </p>
      {held !== undefined && (
        <>
          <p className="peck-cal-count peck-count">{held.sessions.length}</p>
          <p className="peck-cal-total peck-count">{hoursWords(held.hundredths)}</p>
        </>
      )}
    </>
  );
}

/** The day pressed on a narrow screen: its sessions under the grid, with Add. */
function DayPanel({ day, held, now, offsetMinutes, rounding }: { day: string; held: CalendarDay | undefined; now: Date; offsetMinutes: number; rounding: RoundingStep }) {
  const sessions = held?.sessions ?? [];
  const words = spokenDayWords(day, now);

  return (
    <section className="peck-card peck-cal-panel" aria-label={words}>
      <h2 className="peck-time-day-head">
        <span>{words}</span>
        <span className="peck-count">{hoursWords(held?.hundredths ?? 0)} h</span>
      </h2>
      {sessions.length === 0 ? (
        <p className="peck-cal-panel-empty">No sessions.</p>
      ) : (
        <ol className="peck-time-sessions">
          {sessions.map((session) => (
            <SessionItem key={session.id} session={session} offsetMinutes={offsetMinutes} now={now} rounding={rounding} />
          ))}
        </ol>
      )}
      {day <= today(now) && (
        <CalendarLink href={newSessionPath(day)} className="peck-button peck-button--quiet peck-time-add" label={`Add a session on ${words}`} tabIndex={0}>
          Add
        </CalendarLink>
      )}
    </section>
  );
}

export type TimeCalendarProps = {
  sessions: readonly TimeSession[];
  offsetMinutes: number;
  month: Period;
  now: Date;
  rounding: RoundingStep;
  /** A phone's width: a day shows a count and a total, and pressing it lists its sessions under the grid. */
  narrow: boolean;
};

/**
 * The month as a grid of weeks, Monday first. The grid is one focus stop: the day that holds it (today where it is in the
 * month, else the first) takes the Tab, and the arrow keys move between days. What a day holds is named to a screen
 * reader by its label, and its own links wait for a Tab from it. Today, a running session and a pressed day each have a
 * sign beside their colour: a word or a filled number, a dashed border, a thick outline. A day outside the month is empty.
 *
 * Give it a `key` of the month: what a narrow screen has pressed belongs to one month.
 */
export function TimeCalendar({ sessions, offsetMinutes, month, now, rounding, narrow }: TimeCalendarProps) {
  const weeks = calendarWeeks(month);
  const days = calendarDays(sessions, offsetMinutes);
  const todayIs = today(now);
  const first = month.first;
  const [focused, setFocused] = useState(todayIs.slice(0, 7) === first.slice(0, 7) ? todayIs : first);
  const [pressed, setPressed] = useState<string | null>(null);
  const grid = useRef<HTMLDivElement>(null);

  function onKeyDown(event: KeyboardEvent<HTMLDivElement>, day: string) {
    if (event.altKey || event.ctrlKey || event.metaKey) return;
    // A day on a phone is pressed with Enter or Space, where the key is its own; a link inside it keeps its own Enter.
    if (narrow && event.target === event.currentTarget && (event.key === 'Enter' || event.key === ' ')) {
      event.preventDefault();
      setPressed(day);
      return;
    }
    const target = moveDay(day, event.key, month);
    if (target === null) return;
    event.preventDefault();
    if (target === day) return;
    setFocused(target);
    grid.current?.querySelector<HTMLElement>(`[data-day="${target}"]`)?.focus();
  }

  return (
    <>
      <div ref={grid} className={`peck-cal${narrow ? ' peck-cal--narrow' : ''}`} role="grid" aria-label={monthName(first)}>
        <div className="peck-cal-row" role="row">
          {HEADINGS.map((heading) => (
            <div key={heading} className="peck-cal-heading" role="columnheader">
              {heading}
            </div>
          ))}
        </div>
        {weeks.map((week) => (
          <div key={week[0].day} className="peck-cal-row" role="row">
            {week.map(({ day, inMonth }) => {
              if (!inMonth) return <div key={day} className="peck-cal-day peck-cal-day--outside" role="gridcell" aria-hidden="true" />;

              const held = days.get(day);
              const active = day === focused;
              const classes = ['peck-cal-day', day === todayIs && 'peck-cal-day--today', narrow && pressed === day && 'peck-cal-day--pressed'].filter(Boolean).join(' ');

              return (
                <div
                  key={day}
                  className={classes}
                  role="gridcell"
                  data-day={day}
                  tabIndex={active ? 0 : -1}
                  aria-label={daySummary(day, held, now)}
                  aria-selected={narrow ? pressed === day : undefined}
                  onFocus={() => setFocused(day)}
                  onClick={narrow ? () => setPressed(day) : undefined}
                  onKeyDown={(event) => onKeyDown(event, day)}
                >
                  {narrow ? <NarrowDay day={day} held={held} now={now} /> : <WideDay day={day} held={held} month={month} now={now} tabIndex={active ? 0 : -1} />}
                </div>
              );
            })}
          </div>
        ))}
      </div>
      {narrow && <p className="peck-cal-key">Under each day: its sessions, then its hours. Today’s number is filled. Press a day to see its sessions.</p>}
      {narrow && pressed !== null && <DayPanel day={pressed} held={days.get(pressed)} now={now} offsetMinutes={offsetMinutes} rounding={rounding} />}
    </>
  );
}
