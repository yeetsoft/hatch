import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { TimeTicket } from '../keep/timeMonth';
import { SessionTickets } from './TicketChips';

const door: TimeTicket = { key: 'HA-12', title: 'Fix the door', type: 'Task', column: 'In Progress', landed: false };
const sign: TimeTicket = { key: 'HA-9', title: 'Hang the sign', type: 'Story', column: 'Done', landed: true };
const hidden: TimeTicket = { key: '', title: '', type: '', column: '', landed: false };

const draw = (tickets: TimeTicket[]) => renderToStaticMarkup(<SessionTickets tickets={tickets} />);

describe('<SessionTickets>', () => {
  it('draws nothing where the session names no ticket', () => {
    expect(draw([])).toBe('');
  });

  it('draws a link chip for each ticket, in order, that opens it on the board in a new tab', () => {
    const markup = draw([door, sign]);

    expect(markup.indexOf('HA-12')).toBeLessThan(markup.indexOf('HA-9'));
    expect(markup).toContain('href="/issues/HA-12"');
    expect(markup).toContain('href="/issues/HA-9"');
    expect(markup.match(/target="_blank"/g)).toHaveLength(2);
    expect(markup.match(/rel="noopener noreferrer"/g)).toHaveLength(2);
    expect(markup.match(/class="peck-chip peck-chip--link"/g)).toHaveLength(2);
  });

  it('shows the key and the column, and names the title and type for a screen reader', () => {
    const markup = draw([door]);

    expect(markup).toContain('<span class="peck-count">HA-12</span> · In Progress');
    expect(markup).toContain('aria-label="HA-12, Fix the door, Task, In Progress"');
  });

  it('leaves out a column the ticket does not have, and a title', () => {
    const markup = draw([{ ...door, title: '', column: '' }]);

    expect(markup).toContain('aria-label="HA-12, Task"');
    expect(markup).not.toContain(' · ');
  });

  it('draws a ticket the reader may not see as a plain chip reading outside your scope, with no link', () => {
    const markup = draw([hidden]);

    expect(markup).toContain('<span class="peck-chip">outside your scope</span>');
    expect(markup).not.toContain('<a');
  });

  it('says a hidden ticket has landed where it has', () => {
    expect(draw([{ ...hidden, landed: true }])).toContain('outside your scope · landed');
  });

  it('draws several hidden tickets, each its own chip', () => {
    expect(draw([hidden, door, hidden]).match(/outside your scope/g)).toHaveLength(2);
  });
});
