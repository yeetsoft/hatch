import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it, vi } from 'vitest';
import type { TimeSession } from '../keep/timeMonth';
import { formatTime } from '../lib/formatTime';

// `renderMarkdown` wraps DOMPurify, which needs a real `window`: stood in for, as TimeScreen.test.tsx does.
vi.mock('../lib/renderMarkdown', () => ({ renderMarkdown: (source: string) => `<p>${source}</p>` }));
vi.mock('../lib/useRoute', () => ({ go: () => {}, goBack: () => {}, replace: () => {}, useSearch: () => '' }));

const { TimeCalendar } = await import('./TimeCalendar');

// Noon UTC is the same calendar day in any zone from -11 to +11.
const at = (day: string, time: string) => Date.parse(`${day}T${time}:00Z`);
const NOW = new Date(2026, 10, 10, 12, 0, 0);
const month = { kind: 'month' as const, first: '2026-11-01' };
const session = (id: string, start: number, end: number | null): TimeSession => ({
  id,
  startedAt: start,
  endedAt: end,
  purpose: null,
  notes: [],
  tickets: [], lines: [],
  seconds: end === null ? null : Math.floor((end - start) / 1000),
  hours: end === null ? null : Math.round(((end - start) / 3_600_000) * 100) / 100,
  focus: null,
});
const draw = (sessions: TimeSession[], narrow = false) =>
  renderToStaticMarkup(<TimeCalendar sessions={sessions} offsetMinutes={0} month={month} now={NOW} rounding="none" narrow={narrow} />);

/** The markup of one day's cell: from its opening tag to the next day's. */
function cellOf(html: string, day: string): string {
  const own = html.indexOf(`data-day="${day}"`);
  const start = html.lastIndexOf('<div', own);
  const next = html.indexOf('data-day="', own + 1);
  return html.slice(start, next === -1 ? undefined : html.lastIndexOf('<div', next));
}

describe('<TimeCalendar>', () => {
  it('is a grid named for the month, with seven columns from Monday and a row a week', () => {
    const html = draw([]);

    expect(html).toContain('role="grid" aria-label="November 2026"');
    expect(html.match(/role="columnheader"/g)).toHaveLength(7);
    expect(html.indexOf('>Mon<')).toBeLessThan(html.indexOf('>Sun<'));
    expect(html.match(/role="row"/g)).toHaveLength(7); // the heading row and six weeks
    expect(html.match(/data-day=/g)).toHaveLength(30);
  });

  it('draws the grid for an empty month, each day with its Add', () => {
    const html = draw([]);

    expect(html.match(/>Add</g)).toHaveLength(10); // the 1st to today, the 10th: none after
  });

  it('lists a day\'s sessions oldest first, each as its start and its hours, linked to its page', () => {
    const late = session('late', at('2026-11-05', '14:00'), at('2026-11-05', '15:30'));
    const early = session('early', at('2026-11-05', '09:00'), at('2026-11-05', '11:00'));

    const cell = cellOf(draw([late, early]), '2026-11-05');

    expect(cell.indexOf('href="/peck/time/early"')).toBeLessThan(cell.indexOf('href="/peck/time/late"'));
    expect(cell).toContain(`${formatTime(early.startedAt)} · 2.00 h`);
    expect(cell).toContain(`${formatTime(late.startedAt)} · 1.50 h`);
    expect(cell).toContain('3.50 h</p>');
  });

  it('says Running for a session still going, on the day it started, and counts it in no total', () => {
    const running = session('run', at('2026-11-05', '09:00'), null);

    const cell = cellOf(draw([running]), '2026-11-05');

    expect(cell).toContain('peck-cal-session--running');
    expect(cell).toContain('<strong>Running</strong>');
    expect(cell).toContain('0.00 h</p>');
    expect(cell).toContain('1 running');
  });

  it('links Add to the form with its day filled in, and offers none after today', () => {
    const html = draw([]);

    expect(cellOf(html, '2026-11-05')).toContain('href="/peck/time/new?day=2026-11-05"');
    expect(cellOf(html, '2026-11-10')).toContain('href="/peck/time/new?day=2026-11-10"');
    expect(cellOf(html, '2026-11-11')).not.toContain('>Add<');
    expect(cellOf(html, '2026-11-11')).not.toContain('/peck/time/new');
  });

  it('shows three sessions and then how many more, a link to the list at that day', () => {
    const five = [9, 10, 11, 12, 13].map((hour) => session(`s${hour}`, at('2026-11-05', `${String(hour).padStart(2, '0')}:00`), at('2026-11-05', `${String(hour).padStart(2, '0')}:30`)));

    const cell = cellOf(draw(five), '2026-11-05');

    expect(cell.match(/class="peck-cal-session"/g)).toHaveLength(3);
    expect(cell).toContain('href="/peck/time?month=2026-11&amp;day=2026-11-05"');
    expect(cell).toContain('+2 more</a>');
    expect(cell).toContain('2.50 h</p>');
  });

  it('shows no "more" for exactly three', () => {
    const three = [9, 10, 11].map((hour) => session(`s${hour}`, at('2026-11-05', `${String(hour).padStart(2, '0')}:00`), at('2026-11-05', `${String(hour).padStart(2, '0')}:30`)));

    expect(cellOf(draw(three), '2026-11-05')).not.toContain('more');
  });

  it('marks today with a word and a thick outline class, and no other day', () => {
    const html = draw([]);

    expect(cellOf(html, '2026-11-10')).toContain('peck-cal-day--today');
    expect(cellOf(html, '2026-11-10')).toContain('>Today<');
    expect(cellOf(html, '2026-11-09')).not.toContain('Today');
  });

  it('gives each day a spoken label with its date, its sessions and its hours', () => {
    const html = draw([session('a', at('2026-11-10', '09:00'), at('2026-11-10', '11:00')), session('b', at('2026-11-10', '14:00'), at('2026-11-10', '15:30'))]);

    expect(html).toContain('aria-label="Tuesday 10 November, today, 2 sessions, 3.50 hours"');
    expect(html).toContain('aria-label="Monday 9 November, no sessions"');
  });

  it('holds the Tab at one day, today, and leaves the others\' links out of the tab order', () => {
    const html = draw([session('a', at('2026-11-05', '09:00'), at('2026-11-05', '10:00')), session('b', at('2026-11-10', '09:00'), at('2026-11-10', '10:00'))]);

    expect(cellOf(html, '2026-11-10')).toContain('tabindex="0"');
    expect(cellOf(html, '2026-11-05')).toContain('tabindex="-1"');
    expect(html.match(/role="gridcell" data-day="[^"]+" tabindex="0"/g)).toHaveLength(1);
  });

  it('starts the Tab at the 1st in a month that is not this one', () => {
    const html = renderToStaticMarkup(<TimeCalendar sessions={[]} offsetMinutes={0} month={{ kind: 'month', first: '2026-09-01' }} now={NOW} rounding="none" narrow={false} />);

    expect(cellOf(html, '2026-09-01')).toContain('tabindex="0"');
  });

  it('leaves a day outside the month empty, hidden from a screen reader and out of the tab order', () => {
    const html = draw([session('a', at('2026-10-31', '09:00'), at('2026-10-31', '10:00'))]);

    const outside = html.match(/<div class="peck-cal-day peck-cal-day--outside"[^>]*><\/div>/g);
    expect(outside).toHaveLength(6 + 6); // six days of October before Sunday the 1st, and six of December after Monday the 30th
    expect(outside?.[0]).toContain('aria-hidden="true"');
    expect(outside?.[0]).not.toContain('tabindex');
    expect(html).not.toContain('/peck/time/new?day=2026-10-31');
  });

  describe('on a narrow screen', () => {
    const sessions = [session('a', at('2026-11-05', '09:00'), at('2026-11-05', '11:00')), session('b', at('2026-11-05', '14:00'), at('2026-11-05', '15:30'))];

    it('shows a day\'s count and its total, and no session link and no Add', () => {
      const html = draw(sessions, true);
      const cell = cellOf(html, '2026-11-05');

      expect(cell).toContain('<p class="peck-cal-count peck-count">2</p>');
      expect(cell).toContain('<p class="peck-cal-total peck-count">3.50</p>');
      expect(cell).not.toContain('href=');
      expect(cell).not.toContain('Add');
      expect(html).not.toContain('href="/peck/time/a"');
    });

    it('makes each day in the month selectable and presses none to begin with', () => {
      const html = draw(sessions, true);

      expect(html.match(/aria-selected="false"/g)).toHaveLength(30);
      expect(html).not.toContain('peck-cal-panel');
    });

    it('fills today\'s number, as well as outlining it', () => {
      expect(cellOf(draw([], true), '2026-11-10')).toContain('peck-cal-number--today');
    });

    it('keeps the grid\'s spoken labels', () => {
      expect(draw(sessions, true)).toContain('aria-label="Thursday 5 November, 2 sessions, 3.50 hours"');
    });
  });
});
