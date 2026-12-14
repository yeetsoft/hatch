import { renderToStaticMarkup } from 'react-dom/server';
import { beforeEach, describe, expect, it, vi } from 'vitest';

let search = '';

vi.mock('../lib/renderMarkdown', () => ({ renderMarkdown: (source: string) => `<p>${source}</p>` }));
vi.mock('./ClockInButton', () => ({ ClockInButton: () => 'the clock in button' }));
vi.mock('./StatusStrip', () => ({ StatusStrip: () => 'the status strip' }));
vi.mock('@hatch/ui/signIn', () => ({ signInHref: () => '/auth/sign-in' }));
vi.mock('../lib/useRoute', () => ({ go: () => {}, goBack: () => {}, replace: () => {}, useSearch: () => search }));
vi.mock('../keep', () => ({ keep: { setRounding: () => Promise.resolve({ kind: 'ok' }) } }));
vi.mock('../lib/useSignal', () => ({ useSignal: () => true }));
vi.mock('../lib/useTimeMonth', () => ({
  useTimeMonth: () => ({
    state: {
      kind: 'ready',
      rounding: 'none',
      sessions: [{ id: 'a', startedAt: Date.parse('2026-11-05T09:00:00Z'), endedAt: Date.parse('2026-11-05T11:30:00Z'), purpose: null, notes: [], tickets: [], lines: [], seconds: 9000, hours: 2.5, focus: null }],
    },
    retry: () => {},
    refresh: () => {},
  }),
}));

const { TimeScreen } = await import('./TimeScreen');

describe('<TimeScreen> views', () => {
  beforeEach(() => {
    search = '';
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

  it('names the switch View, beside the month', () => {
    search = '?month=2026-11&view=calendar';

    const html = renderToStaticMarkup(<TimeScreen />);

    expect(html).toContain('role="group" aria-label="View"');
    expect(html).toContain('role="group" aria-label="Month"');
  });
});
