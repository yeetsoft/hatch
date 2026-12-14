import { renderToStaticMarkup } from 'react-dom/server';
import { beforeEach, describe, expect, it, vi } from 'vitest';

let search = '';
let running = false;
let empty = false;

vi.mock('../lib/renderMarkdown', () => ({ renderMarkdown: (source: string) => `<p>${source}</p>` }));
vi.mock('./ClockInButton', () => ({ ClockInButton: () => 'the clock in button' }));
vi.mock('./StatusStrip', () => ({ StatusStrip: () => 'the status strip' }));
vi.mock('@hatch/ui/signIn', () => ({ signInHref: () => '/auth/sign-in' }));
vi.mock('../lib/useRoute', () => ({ go: () => {}, goBack: () => {}, replace: () => {}, useSearch: () => search }));
vi.mock('../keep', () => ({ keep: { setRounding: () => Promise.resolve({ kind: 'ok' }) } }));
vi.mock('../lib/useMonthTickets', () => ({ useMonthTickets: () => ({ state: { kind: 'ready', tickets: [{ key: 'HA-12', title: 'A title', type: 'Task', column: 'In Progress', landed: false, days: ['2026-11-05'] }], hidden: 1 }, retry: () => {} }) }));
vi.mock('../lib/useSignal', () => ({ useSignal: () => true }));
vi.mock('../lib/useTimeMonth', () => ({
  useTimeMonth: () => ({
    state: {
      kind: 'ready',
      rounding: 'none',
      sessions: empty ? [] : [
        { id: 'a', startedAt: Date.parse('2026-11-05T09:00:00Z'), endedAt: Date.parse('2026-11-05T11:30:00Z'), purpose: null, notes: [], tickets: [], lines: [], seconds: 9000, hours: 2.5, focus: null },
        ...(running ? [{ id: 'b', startedAt: Date.parse('2026-11-06T09:00:00Z'), endedAt: null, purpose: null, notes: [], tickets: [], lines: [], seconds: null, hours: null, focus: null }] : []),
      ],
    },
    retry: () => {},
    refresh: () => {},
  }),
}));

const { TimeScreen } = await import('./TimeScreen');

describe('<TimeScreen> views', () => {
  beforeEach(() => {
    search = '';
    running = false;
    empty = false;
  });

  it('opens the list, with List pressed and no calendar, where the address names no view', () => {
    search = '?month=2026-11';

    const html = renderToStaticMarkup(<TimeScreen />);

    expect(html).toContain('<button type="button" class="peck-report-choice" aria-pressed="true">List</button>');
    expect(html).toContain('aria-pressed="false">Calendar</button>');
    expect(html).not.toContain('role="grid"');
    expect(html).toContain('id="time-day-2026-11-05"');
  });

  it('opens the calendar for view=calendar, with Calendar pressed, and keeps the masthead\'s totals and rounding', () => {
    search = '?month=2026-11&view=calendar';

    const html = renderToStaticMarkup(<TimeScreen />);

    expect(html).toContain('aria-pressed="true">Calendar</button>');
    expect(html).toContain('aria-pressed="false">List</button>');
    expect(html).toContain('role="grid" aria-label="November 2026"');
    expect(html).toContain('2.50 h · 1 session');
    expect(html).toContain('Round hours');
    expect(html).not.toContain('class="peck-time-day"');
  });

  it('offers Download CSV with the count of ended sessions, in the list and in the calendar', () => {
    for (const view of ['', '&view=calendar']) {
      search = `?month=2026-11${view}`;

      const html = renderToStaticMarkup(<TimeScreen />);

      expect(html).toContain('Download CSV');
      expect(html).toMatch(/1 session(<!-- -->)? in the file./);
      expect(html).not.toContain('running session');
      expect(html.indexOf('Round hours')).toBeLessThan(html.indexOf('Download CSV'));
    }
  });

  it('adds the running-session sentence where a shown session is running', () => {
    search = '?month=2026-11';
    running = true;

    const html = renderToStaticMarkup(<TimeScreen />);

    expect(html).toContain('Your running session is left out until you clock out.');
  });

  it('draws no Download CSV for a month with no session', () => {
    search = '?month=2026-11';
    empty = true;

    const html = renderToStaticMarkup(<TimeScreen />);

    expect(html).not.toContain('Download CSV');
    expect(html).not.toContain('in the file');
  });

  it('names the switch View, beside the month', () => {
    search = '?month=2026-11&view=calendar';

    const html = renderToStaticMarkup(<TimeScreen />);

    expect(html).toContain('role="group" aria-label="View"');
    expect(html).toContain('role="group" aria-label="Month"');
  });

  it('draws the Tickets section under the list, and under the calendar, once the sessions are drawn', () => {
    search = '?month=2026-11';
    const list = renderToStaticMarkup(<TimeScreen />);
    search = '?month=2026-11&view=calendar';
    const calendar = renderToStaticMarkup(<TimeScreen />);

    for (const html of [list, calendar]) {
      expect(html).toContain('<section class="peck-month-tickets" aria-label="Tickets">');
      expect(html).toContain('href="/issues/HA-12"');
      expect(html).toContain('and 1 more');
    }
    expect(list.indexOf('time-day-2026-11-05')).toBeLessThan(list.indexOf('aria-label="Tickets"'));
    expect(calendar.indexOf('role="grid"')).toBeLessThan(calendar.indexOf('aria-label="Tickets"'));
  });
});
