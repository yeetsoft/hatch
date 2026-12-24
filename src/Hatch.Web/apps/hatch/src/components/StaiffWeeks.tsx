import { useCallback } from 'react';
import { Card, Table } from '@hatch/ui';
import { getWaiting, getWaitWeeks } from '../api/client';
import {
  barPercent,
  openWaitsWords,
  shareWords,
  waitedHoursWords,
  weeksHeadingWords,
  weeksWhatTheyAreWords,
  weekWords,
} from '../lib/staiff';
import { useLoaded } from '../lib/useLoaded';
import { useScope } from '../lib/useScope';
import type { WaitingItem, WaitWeek } from '../types';

interface WeeksRecord {
  weeks: WaitWeek[];
  waiting: WaitingItem[];
}

/**
 * The twelve weeks and the line on what they leave out. Pure of the load, so a
 * test can render it from props.
 */
export function StaiffWeeksBody({ weeks, waiting, now }: WeeksRecord & { now: Date }) {
  return (
    <>
      <p className="hatch-staiff-note">{openWaitsWords(waiting, now)}</p>
      <Card flush>
        <Table scroll className="hatch-staiff-weeks">
          <thead>
            <tr>
              <th scope="col">Week of</th>
              <th scope="col">Hours waited</th>
              <th scope="col">Finished</th>
              <th scope="col">Waited at all</th>
              <th scope="col">Share of time</th>
            </tr>
          </thead>
          <tbody>
            {weeks.map((week) => (
              <tr key={week.from}>
                <td data-label="Week of">
                  {weekWords(week.from)}
                  {!week.finished && <span className="hatch-staiff-week-mark">so far</span>}
                  {week.firstPass && <span className="hatch-staiff-week-mark">First pass</span>}
                </td>
                <td data-label="Hours waited" className="hatch-staiff-week-cell">
                  <div className="hatch-staiff-week-hours">
                    <span className="hatch-staiff-week-track" aria-hidden="true">
                      <span
                        className={
                          week.finished
                            ? 'hatch-staiff-week-fill'
                            : 'hatch-staiff-week-fill hatch-staiff-week-fill-open'
                        }
                        style={{ width: `${barPercent(week, weeks)}%` }}
                      />
                    </span>
                    <span>{waitedHoursWords(week.personHours)}</span>
                  </div>
                </td>
                <td data-label="Finished">{week.tickets}</td>
                <td data-label="Waited at all">{week.waited}</td>
                <td data-label="Share of time">{shareWords(week.share)}</td>
              </tr>
            ))}
          </tbody>
        </Table>
      </Card>
    </>
  );
}

/**
 * Whether work is waiting on people for fewer hours each week. It follows the
 * page's project scope, and is read when the page opens and on focus rather
 * than on the minute: a finished week does not change.
 */
export function StaiffWeeks() {
  const { ids, isScoped, loaded } = useScope();

  const load = useCallback(async (): Promise<(WeeksRecord & { now: Date }) | null> => {
    /* Waits on the project list: the address holds keys, and the routes take ids. */
    if (!loaded) return null;

    const projectIds = isScoped ? ids : undefined;
    const [answer, waiting] = await Promise.all([getWaitWeeks(projectIds), getWaiting(projectIds)]);

    return { weeks: answer.weeks, waiting: waiting.items, now: new Date() };
  }, [ids, isScoped, loaded]);

  const { data, error } = useLoaded(load);

  return (
    <section className="hatch-staiff-section" aria-labelledby="staiff-weeks">
      <h2 id="staiff-weeks" className="hatch-staiff-heading">
        {weeksHeadingWords()}
      </h2>
      <p className="hatch-staiff-note">{weeksWhatTheyAreWords()}</p>
      {error && <p className="text-danger">{error}</p>}
      {data ? <StaiffWeeksBody {...data} /> : !error && <p className="hatch-staiff-note">Loading…</p>}
    </section>
  );
}
