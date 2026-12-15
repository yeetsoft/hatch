import { renderToStaticMarkup } from 'react-dom/server';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { MonthTicket } from '../keep/monthTickets';
import type { MonthTicketsState } from '../lib/useMonthTickets';

let state: MonthTicketsState = { kind: 'loading' };
const saved: { text: string; name: string }[] = [];

vi.mock('../lib/useMonthTickets', () => ({ useMonthTickets: () => ({ state, retry: () => {} }) }));
vi.mock('../lib/saveText', () => ({ saveText: (text: string, name: string) => saved.push({ text, name }) }));

const { DownloadBrief, MonthTickets, MonthTicketsList } = await import('./MonthTickets');

const ticket = (key: string, title: string, days: string[], column = 'In Progress'): MonthTicket => ({ key, title, type: 'Task', column, landed: false, days });
const draw = () => renderToStaticMarkup(<MonthTickets month="2026-11" offsetMinutes={0} />);

describe('<MonthTickets>', () => {
  beforeEach(() => {
    state = { kind: 'loading' };
    saved.length = 0;
  });

  it('is a section named Tickets with a heading', () => {
    state = { kind: 'ready', tickets: [ticket('HA-12', 'A title', ['2026-11-03'])], hidden: 0 };

    const html = draw();

    expect(html).toContain('<section class="peck-month-tickets" aria-label="Tickets">');
    expect(html).toContain('<h2 class="peck-month-tickets-head">Tickets</h2>');
  });

  it('has a row for each ticket, in order, each a link to the ticket on the board in a new tab', () => {
    state = { kind: 'ready', tickets: [ticket('HA-12', 'A title', ['2026-11-03']), ticket('HA-3', 'Another <one>', ['2026-11-04'], 'Done')], hidden: 0 };

    const html = draw();

    expect(html).toContain('<a class="peck-month-ticket" href="/issues/HA-12" target="_blank" rel="noopener noreferrer"><span class="peck-count">HA-12</span><span class="peck-month-ticket-title">A title</span><span class="peck-month-ticket-column">In Progress</span></a>');
    expect(html).toContain('href="/issues/HA-3"');
    expect(html).toContain('Another &lt;one&gt;');
    expect(html.indexOf('HA-12')).toBeLessThan(html.indexOf('HA-3'));
    expect(html).toContain('Copy as text');
    expect(html).toContain('Download');
  });

  it('says how many more are outside the person’s scope, and for one says only more', () => {
    state = { kind: 'ready', tickets: [ticket('HA-12', 'A title', ['2026-11-03'])], hidden: 2 };
    expect(draw()).toContain('<p class="peck-month-tickets-hidden">and 2 more outside your scope</p>');

    state = { kind: 'ready', tickets: [ticket('HA-12', 'A title', ['2026-11-03'])], hidden: 1 };
    expect(draw()).toContain('<p class="peck-month-tickets-hidden">and 1 more</p>');
  });

  it('says no ticket was named, with neither button, for a month that named none', () => {
    state = { kind: 'ready', tickets: [], hidden: 0 };

    const html = draw();

    expect(html).toContain('No ticket was named in November 2026.');
    expect(html).not.toContain('Copy as text');
    expect(html).not.toContain('Download');
    expect(html).not.toContain('<ul');
  });

  it('says only the hidden sentence, with neither button, where every ticket named is hidden', () => {
    state = { kind: 'ready', tickets: [], hidden: 2 };

    const html = draw();

    expect(html).toContain('and 2 more outside your scope');
    expect(html).not.toContain('No ticket was named');
    expect(html).not.toContain('Copy as text');
  });

  it('says tickets need signal, and offers Try again, with no signal', () => {
    state = { kind: 'no-signal' };

    const html = draw();

    expect(html).toContain('Tickets need signal. It reads again when signal returns.');
    expect(html).toContain('>Try again</button>');
    expect(html).not.toContain('Copy as text');
  });

  it('says it could not read, and offers Try again, where the read failed', () => {
    state = { kind: 'failed' };

    expect(draw()).toContain('Couldn’t read your tickets.');
    expect(draw()).toContain('>Try again</button>');
  });

  it('says it is reading while it reads', () => {
    expect(draw()).toContain('Reading your tickets…');
  });
});

describe('<DownloadBrief>', () => {
  it('saves the markdown brief as tickets-2026-11.md, its links made from the origin it is given', () => {
    saved.length = 0;
    const button = DownloadBrief({ month: '2026-11', tickets: [ticket('HA-12', 'A title', ['2026-11-03', '2026-11-05'])], hidden: 2, origin: 'https://hatch.example' });

    (button.props as { onClick: () => void }).onClick();

    expect(saved).toEqual([
      {
        name: 'tickets-2026-11.md',
        text: '# Tickets named in November 2026\n\n- [HA-12](https://hatch.example/issues/HA-12) A title · In Progress · 3 Nov, 5 Nov\n\n*and 2 more outside your scope*\n',
      },
    ]);
  });
});

describe('<MonthTicketsList>', () => {
  it('draws the brief it is given with no hook of its own', () => {
    const html = renderToStaticMarkup(<MonthTicketsList month="2026-11" tickets={[ticket('HA-1', 'One', ['2026-11-01'])]} hidden={0} origin="https://x.test" />);

    expect(html).toContain('HA-1');
  });
});
