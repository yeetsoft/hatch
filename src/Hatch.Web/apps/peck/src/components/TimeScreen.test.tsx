import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it, vi } from 'vitest';
import type { RoundingStep, TimeNote, TimeSession } from '../keep/timeMonth';
import { formatTime } from '../lib/formatTime';
import { sessionsQuery } from '../lib/timeMonth';

// `renderMarkdown` wraps DOMPurify, which needs a real `window`: stood in for, as NoteScreen.test.tsx does.
vi.mock('../lib/renderMarkdown', () => ({ renderMarkdown: (source: string) => `<p>${source}</p>` }));
vi.mock('./ClockInButton', () => ({ ClockInButton: () => 'the clock in button' }));
vi.mock('./StatusStrip', () => ({ StatusStrip: () => 'the status strip' }));
vi.mock('@hatch/ui/signIn', () => ({ signInHref: () => '/auth/sign-in' }));
vi.mock('../lib/useRoute', () => ({ go: () => {}, goBack: () => {}, replace: () => {}, useSearch: () => '' }));
vi.mock('../keep', () => ({ keep: { setRounding: () => Promise.resolve({ kind: 'ok' }) } }));
vi.mock('../lib/useMonthTickets', () => ({ useMonthTickets: () => ({ state: { kind: 'ready', tickets: [{ key: 'HA-12', title: 'A title', type: 'Task', column: 'In Progress', landed: false, days: ['2026-11-05'] }], hidden: 1 }, retry: () => {} }) }));

const { AddSessionLink, RoundingControl, SessionItem, TimeBody, TimeWaiting } = await import('./TimeScreen');

// Noon UTC is the same calendar day in any zone from -11 to +11, so the days named below hold whatever zone runs the test.
const at = (day: string, time: string) => Date.parse(`${day}T${time}:00Z`);
const NOW = new Date(2026, 11, 14, 12, 0, 0);
const month = { kind: 'month' as const, first: '2026-11-01' };
const query = { ...sessionsQuery(month), offsetMinutes: 0 };
const note = (id: string, when: number, text: string): TimeNote => ({ id, at: when, text });
const session = (id: string, start: number, end: number | null, extra: Partial<TimeSession> = {}): TimeSession => ({
  id,
  startedAt: start,
  endedAt: end,
  purpose: null,
  notes: [],
  tickets: [], lines: [],
  seconds: end === null ? null : Math.floor((end - start) / 1000),
  hours: end === null ? null : Math.round(((end - start) / 3_600_000) * 100) / 100,
  focus: null,
  ...extra,
});
const draw = (sessions: TimeSession[], rounding: RoundingStep = 'none') => renderToStaticMarkup(<TimeBody sessions={sessions} query={query} month={month} now={NOW} rounding={rounding} />);

describe('<SessionItem>', () => {
  it('links its time line to the session\'s own page, a link so copy-link works', () => {
    const start = at('2026-11-10', '12:00');
    const html = renderToStaticMarkup(<SessionItem session={session('ws 1', start, start + 3_600_000)} offsetMinutes={0} now={NOW} rounding="none" />);

    expect(html).toContain('<a class="peck-time-open" href="/peck/time/ws%201">');
  });

  it('links a running session\'s line too', () => {
    const html = renderToStaticMarkup(<SessionItem session={session('run', NOW.getTime() - 3_600_000, null)} offsetMinutes={0} now={NOW} rounding="none" />);

    expect(html).toContain('href="/peck/time/run"');
  });

  it('says when the session ran and its hours to two places', () => {
    const start = at('2026-11-10', '12:00');
    const end = at('2026-11-10', '14:30');

    const html = renderToStaticMarkup(<SessionItem session={session('a', start, end)} offsetMinutes={0} now={NOW} rounding="none" />);

    expect(html).toContain(`${formatTime(start)}–${formatTime(end)} · 2.50 h`);
  });

  it('puts a short date on an end that falls on another day', () => {
    const start = at('2026-11-30', '12:00');
    const end = at('2026-12-01', '12:30');

    const html = renderToStaticMarkup(<SessionItem session={session('a', start, end)} offsetMinutes={0} now={NOW} rounding="none" />);

    expect(html).toContain(`${formatTime(start)}–1 Dec ${formatTime(end)} · 24.50 h`);
  });

  it('shows the purpose where it has one, and none where it has none', () => {
    const start = at('2026-11-10', '12:00');
    const end = at('2026-11-10', '13:00');

    expect(renderToStaticMarkup(<SessionItem session={session('a', start, end, { purpose: 'Invoices' })} offsetMinutes={0} now={NOW} rounding="none" />)).toContain('<p class="peck-time-purpose">Invoices</p>');
    expect(renderToStaticMarkup(<SessionItem session={session('a', start, end)} offsetMinutes={0} now={NOW} rounding="none" />)).not.toContain('peck-time-purpose');
  });

  it('shows its Focus time under its notes where it has some, and draws nothing where it has none', () => {
    const start = at('2026-11-10', '12:00');
    const end = at('2026-11-10', '13:00');
    const focus = { seconds: 4200, todos: [{ seconds: 4200, todo: { key: 'TODO-1', title: 'Sweep the hall', listKey: 'TODO', listName: 'Todos' } }] };

    expect(renderToStaticMarkup(<SessionItem session={session('a', start, end, { focus })} offsetMinutes={0} now={NOW} rounding="none" />)).toContain('1 h 10 min in Focus');
    expect(renderToStaticMarkup(<SessionItem session={session('a', start, end)} offsetMinutes={0} now={NOW} rounding="none" />)).not.toContain('in Focus');
  });

  it('shows its notes in order, each with its time and drawn as markdown, with a date only on another day', () => {
    const start = at('2026-11-30', '12:00');
    const same = at('2026-11-30', '12:30');
    const next = at('2026-12-01', '00:30');

    const html = renderToStaticMarkup(
      <SessionItem session={session('a', start, at('2026-12-01', '01:00'), { notes: [note('n1', same, '**bold**'), note('n2', next, 'after midnight')] })} offsetMinutes={0} now={NOW} rounding="none" />,
    );

    expect(html).toContain(`>${formatTime(same)}</time>`);
    expect(html).toContain(`>1 Dec ${formatTime(next)}</time>`);
    expect(html.indexOf('**bold**')).toBeLessThan(html.indexOf('after midnight'));
    expect(html).toContain('<p>**bold**</p>');
  });

  it('draws the tickets of the session as chips under the purpose, and links a key in a note that names one', () => {
    const start = at('2026-11-30', '12:00');
    const door = { key: 'HA-12', title: 'Fix the door', type: 'Task', column: 'In Progress', landed: false };

    const html = renderToStaticMarkup(
      <SessionItem
        session={session('a', start, start + 3_600_000, { purpose: 'The door', tickets: [door, { key: '', title: '', type: '', column: '', landed: false }], notes: [note('n', start, 'Did ha-12 and HA-99')] })}
        offsetMinutes={0}
        now={NOW}
        rounding="none"
      />,
    );

    expect(html).toContain('class="peck-chip peck-chip--link"');
    expect(html).toContain('aria-label="HA-12, Fix the door, Task, In Progress"');
    expect(html).toContain('outside your scope');
    expect(html.indexOf('The door')).toBeLessThan(html.indexOf('peck-session-tickets'));
    expect(html).toContain('<p>Did <a class="peck-ticket-link" href="/issues/HA-12" target="_blank" rel="noopener noreferrer">ha-12</a> and HA-99</p>');
  });

  it('draws no chips where the session names no ticket', () => {
    const start = at('2026-11-30', '12:00');

    expect(renderToStaticMarkup(<SessionItem session={session('a', start, start + 3_600_000)} offsetMinutes={0} now={NOW} rounding="none" />)).not.toContain('peck-session-tickets');
  });

  it('folds a long note behind Show more, and a short one not', () => {
    const start = at('2026-11-10', '12:00');
    const many = Array.from({ length: 7 }, (_, i) => `line ${i}`).join('\n');

    const long = renderToStaticMarkup(<SessionItem session={session('a', start, start + 3_600_000, { notes: [note('n', start, many)] })} offsetMinutes={0} now={NOW} rounding="none" />);
    const short = renderToStaticMarkup(<SessionItem session={session('a', start, start + 3_600_000, { notes: [note('n', start, 'brief')] })} offsetMinutes={0} now={NOW} rounding="none" />);

    expect(long).toContain('peck-time-note-text--folded');
    expect(long).toMatch(/<button[^>]*aria-expanded="false"[^>]*>Show more<\/button>/);
    expect(short).not.toContain('Show more');
    expect(short).not.toContain('folded');
  });

  it('is marked running, with its time so far, and no hours', () => {
    const start = NOW.getTime() - (72 * 60_000);

    const html = renderToStaticMarkup(<SessionItem session={session('a', start, null)} offsetMinutes={0} now={NOW} rounding="none" />);

    expect(html).toContain('Running · 1h 12m so far');
    expect(html).toContain('peck-time-session--running');
    expect(html).not.toContain(' h<');
  });

  it('shows its exact length beside its hours where rounding moved the figure', () => {
    const start = at('2026-11-10', '12:00');
    const end = start + 9437 * 1000; // 2:37:17 -> rounds to 2.50 h at the quarter
    const moved = session('a', start, end, { hours: 2.5 });

    const html = renderToStaticMarkup(<SessionItem session={moved} offsetMinutes={0} now={NOW} rounding="quarter" />);

    expect(html).toContain(`${formatTime(start)}–${formatTime(end)} · 2.50 h · 2:37`);
  });

  it('shows no exact length with no rounding chosen, or where rounding did not move the figure', () => {
    const start = at('2026-11-10', '12:00');
    const end = start + 9000 * 1000; // exactly 2.5 hours already

    expect(renderToStaticMarkup(<SessionItem session={session('a', start, end, { hours: 2.5 })} offsetMinutes={0} now={NOW} rounding="none" />)).toContain('2.50 h</a>');
    expect(renderToStaticMarkup(<SessionItem session={session('a', start, end, { hours: 2.5 })} offsetMinutes={0} now={NOW} rounding="quarter" />)).toContain('2.50 h</a>');
  });

  it('lists a session that rounds to nothing as 0.00 h', () => {
    const start = at('2026-11-10', '12:00');
    const end = start + 200 * 1000;

    const html = renderToStaticMarkup(<SessionItem session={session('a', start, end, { hours: 0 })} offsetMinutes={0} now={NOW} rounding="quarter" />);

    expect(html).toContain('0.00 h · 0:03');
  });
});

describe('<SessionItem> with todo lines', () => {
  const start = at('2026-11-30', '12:00');
  const todo = { key: 'ML-3', title: 'Fix the door', listKey: 'ML', listName: 'Home' };
  const line = (id: string, when: number, kind: 'todo_made' | 'todo_done', seen: typeof todo | null = todo) => ({ id, kind, at: when, todo: seen });
  const draws = (extra: Partial<TimeSession>) => renderToStaticMarkup(<SessionItem session={session('a', start, start + 3_600_000, extra)} offsetMinutes={0} now={NOW} rounding="none" />);

  it('draws a line among the notes in time order, Made in bold with its title linking to the todo', () => {
    const html = draws({
      notes: [note('n1', start + 600_000, 'First'), note('n2', start + 1_800_000, 'Last')],
      lines: [line('l1', start + 1_200_000, 'todo_made')],
    });

    expect(html.indexOf('First')).toBeLessThan(html.indexOf('Fix the door'));
    expect(html.indexOf('Fix the door')).toBeLessThan(html.indexOf('Last'));
    expect(html).toContain('<strong class="peck-todo-line-word">Made</strong>');
    expect(html).toContain('href="/peck/lists/ML/todos/ML-3"');
    expect(html).toContain(`>${formatTime(start + 1_200_000)}</time>`);
  });

  it('draws a session with only lines, and a Done line', () => {
    const html = draws({ lines: [line('l1', start + 600_000, 'todo_done')] });

    expect(html).toContain('peck-time-notes');
    expect(html).toContain('>Done</strong>');
  });

  it('says a todo the person cannot see with no link, and gives no buttons or Edit', () => {
    const html = draws({ lines: [line('l1', start + 600_000, 'todo_made', null)] });

    expect(html).toContain('Made a todo you can no longer see');
    expect(html).not.toContain('Fix the door');
    expect(html).not.toContain('href="/peck/lists');
    expect(html).not.toContain('<button');
    expect(html).not.toContain('Edit');
  });

  it('puts a date on a line made on another day than its session began', () => {
    const next = at('2026-12-01', '00:30');

    expect(draws({ lines: [line('l1', next, 'todo_made')] })).toContain(`1 Dec ${formatTime(next)}`);
  });

  it('draws no list where there are neither notes nor lines', () => {
    expect(draws({})).not.toContain('peck-time-notes');
  });
});

describe('<RoundingControl>', () => {
  it('has a legend and the three choices, Exact, Quarter hour and Half hour, the step in force checked', () => {
    const html = renderToStaticMarkup(<RoundingControl step="quarter" onChanged={() => {}} />);

    expect(html).toContain('Round hours');
    expect(html).toMatch(/Exact[\s\S]*Quarter hour[\s\S]*Half hour/);
    expect(html).toMatch(/checked="" value="quarter"/);
    expect(html).not.toMatch(/checked="" value="none"/);
  });
});

describe('<TimeBody>', () => {
  it('groups the sessions by day, newest day first, each day headed by its date and its hours', () => {
    const html = draw([
      session('old', at('2026-11-03', '12:00'), at('2026-11-03', '13:00')),
      session('am', at('2026-11-30', '10:00'), at('2026-11-30', '11:30')),
      session('pm', at('2026-11-30', '12:30'), at('2026-11-30', '13:30')),
    ]);

    expect(html).toContain('<span>Mon 30 Nov</span><span class="peck-count">2.50 h</span>');
    expect(html).toContain('<span>Tue 3 Nov</span><span class="peck-count">1.00 h</span>');
    expect(html.indexOf('Mon 30 Nov')).toBeLessThan(html.indexOf('Tue 3 Nov'));
  });

  it('lists a running session first, marked, and counts it in no day', () => {
    const run = session('run', NOW.getTime() - 3_600_000, null);
    const html = draw([session('done', at('2026-11-30', '12:00'), at('2026-11-30', '13:00')), run]);

    expect(html.indexOf('Running')).toBeLessThan(html.indexOf('1.00 h'));
    expect(html).toContain('<span class="peck-count">0.00 h</span>');
  });

  it('lists a session that crosses midnight under the day it started', () => {
    const html = draw([session('x', at('2026-11-30', '12:00'), at('2026-12-01', '12:30'))]);

    expect(html).toContain('<span>Mon 30 Nov</span>');
    expect(html).not.toContain('Tue 1 Dec');
  });

  it('says a month with no session is empty, in a sentence, and offers Clock in', () => {
    const html = draw([]);

    expect(html).toContain('You kept no sessions in November.');
    expect(html).toContain('the clock in button');
  });

  it("offers Add a session in the empty month too, on that month's last day", () => {
    const html = draw([]);

    expect(html).toContain('href="/peck/time/new?day=2026-11-30"');
    expect(html).toContain('>Add a session<');
  });
});

describe('<AddSessionLink>', () => {
  const link = (first: string) => renderToStaticMarkup(<AddSessionLink month={{ kind: 'month', first }} now={NOW} />);

  it('is a link to the form, so copy-link and open-in-new-tab work', () => {
    const html = link('2026-12-01');

    expect(html).toMatch(/^<a [^>]*href="\/peck\/time\/new"/);
    expect(html).toContain('>Add a session</a>');
  });

  it('carries no day in this month, and the last day of a month gone by', () => {
    expect(link('2026-12-01')).not.toContain('?day=');
    expect(link('2026-11-01')).toContain('href="/peck/time/new?day=2026-11-30"');
    expect(link('2025-02-01')).toContain('href="/peck/time/new?day=2025-02-28"');
  });
});

describe('<TimeWaiting>', () => {
  it('says Time needs signal, and offers Try again', () => {
    const html = renderToStaticMarkup(<TimeWaiting state="no-signal" onRetry={() => {}} />);

    expect(html).toContain('Time needs signal. It reads again when signal returns.');
    expect(html).toContain('>Try again<');
  });

  it('says it could not read, and offers Try again', () => {
    const html = renderToStaticMarkup(<TimeWaiting state="failed" onRetry={() => {}} />);

    expect(html).toContain('Couldn’t read your time.');
    expect(html).toContain('>Try again<');
  });

  it('asks for a sign-in, and says it is reading while it reads', () => {
    expect(renderToStaticMarkup(<TimeWaiting state="signed-out" onRetry={() => {}} />)).toContain('Sign in to read your time.');
    expect(renderToStaticMarkup(<TimeWaiting state="loading" onRetry={() => {}} />)).toContain('Reading your time…');
  });
});
