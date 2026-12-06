import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { What } from '../keep/changes';
import type { MarkForm } from '../lib/todoMark';
import { FilingCard, FilingChip, LinkedTicketChip, TicketCard, TicketChip } from './TicketChips';
import { Mark, TodoMark } from './TodoMark';

/** The words in some markup, with no tags. */
const words = (markup: string) =>
  markup
    .replace(/<span class="peck-todo-mark-latest">/g, ' ')
    .replace(/<[^>]+>/g, '')
    .replace(/\s+/g, ' ')
    .trim();

const render = (node: Parameters<typeof renderToStaticMarkup>[0]) => words(renderToStaticMarkup(node));

const at = (time: string) => Date.parse(`2026-03-01T${time}:00Z`);

describe('<Mark>', () => {
  it.each([
    ['on-this-phone', 'on this phone'],
    ['sending', 'sending'],
    ['sent', 'sent'],
    ['needs-you', 'needs you'],
  ] as [MarkForm, string][])('says %s in words, as "%s", with a class for it', (form, text) => {
    const markup = renderToStaticMarkup(<Mark form={form} />);

    expect(words(markup)).toBe(text);
    expect(markup).toContain(`class="peck-todo-mark peck-todo-mark--${form}"`);
  });

  it.each([
    ['done', '14:02', 'Done 14:02'],
    ['added', '14:10', 'Added 14:10'],
    ['renamed', '14:20', 'Renamed 14:20'],
    ['edited', '09:05', 'Edited 09:05'],
    ['dropped', '00:00', 'Dropped 00:00'],
    ['reopened', '23:59', 'Reopened 23:59'],
    ['moved', '12:00', 'Moved 12:00'],
    ['commented', '12:01', 'Commented 12:01'],
    ['filed', '12:02', 'Filed 12:02'],
    ['timed', '12:03', 'Timed 12:03'],
  ] as [What, string, string][])('says beside it what was done and when: %s at %s', (what, time, text) => {
    expect(render(<Mark form="on-this-phone" what={what} at={at(time)} zone="UTC" />)).toBe(`on this phone ${text}`);
  });

  it('sets the time in the label face', () => {
    expect(renderToStaticMarkup(<Mark form="sent" what="done" at={at('14:02')} zone="UTC" />)).toContain('<span class="peck-count">14:02</span>');
  });

  it('keeps quiet to a screen reader while sending, since the strip says it', () => {
    expect(renderToStaticMarkup(<Mark form="sending" />)).toContain('aria-live="off"');
    expect(renderToStaticMarkup(<Mark form="sent" />)).not.toContain('aria-live');
  });
});

describe('a mark that can be tapped', () => {
  it('is a button round a mark that needs you, where it is given a way to open', () => {
    const markup = renderToStaticMarkup(<Mark form="needs-you" onOpen={() => {}} />);

    expect(markup).toMatch(/^<button type="button" class="peck-todo-mark-open">/);
    expect(markup).toContain('peck-todo-mark--needs-you');
    expect(words(markup)).toBe('needs you');
  });

  it.each(['sending', 'on-this-phone', 'sent'] as MarkForm[])('is only said, never a button, for %s', (form) => {
    expect(renderToStaticMarkup(<Mark form={form} onOpen={() => {}} />)).not.toContain('<button');
  });

  it('is only said where it is given no way to open', () => {
    expect(renderToStaticMarkup(<Mark form="needs-you" />)).not.toContain('<button');
  });
});

describe('<TodoMark>', () => {
  // Rendered on the server, where no effect runs and nothing has been read.
  it('is nothing before anything has been read', () => {
    expect(renderToStaticMarkup(<TodoMark todo="AAA-1" />)).toBe('');
  });
});

describe('the ticket chips', () => {
  const ticket = { key: 'AAA-12', title: 'Fix the gate', column: 'In Progress', landed: false, waits: true };

  it('says a ticket not yet filed files when you land', () => {
    expect(render(<FilingChip />)).toBe('Ticket files when you land');
  });

  it('shows a linked ticket by key and column', () => {
    expect(render(<LinkedTicketChip ticket={ticket} asOf={at('09:14')} noSignal={false} zone="UTC" />)).toBe('AAA-12 · In Progress');
  });

  it('adds when that was heard while there is no signal, the time in the label face', () => {
    const chip = <LinkedTicketChip ticket={ticket} asOf={at('09:14')} noSignal zone="UTC" />;

    expect(render(chip)).toBe('AAA-12 · In Progress · as of 09:14');
    expect(renderToStaticMarkup(chip)).toContain('<span class="peck-count">09:14</span>');
    expect(renderToStaticMarkup(chip)).toContain('<span class="peck-count">AAA-12</span>');
  });

  it('says how many more tickets there are, and says so to a screen reader', () => {
    const markup = renderToStaticMarkup(<LinkedTicketChip ticket={ticket} more={2} asOf={0} noSignal={false} />);

    expect(markup).toContain('<span class="peck-count" aria-hidden="true">+2</span>');
    expect(markup).toContain('<span class="peck-sr-only"> and 2 more</span>');
  });

  it('says nothing more for a todo with one ticket', () => {
    expect(renderToStaticMarkup(<LinkedTicketChip ticket={ticket} asOf={0} noSignal={false} />)).not.toContain('+');
  });

  it('reads "outside your scope" for a key the reader may not see, with the column dropped, and landed where it has', () => {
    const hidden = { key: '', title: '', column: '', landed: false, waits: true };

    expect(render(<LinkedTicketChip ticket={hidden} asOf={0} noSignal={false} />)).toBe('outside your scope');
    expect(render(<LinkedTicketChip ticket={{ ...hidden, landed: true }} asOf={0} noSignal={false} />)).toBe('outside your scope · landed');
  });

  it('draws no column word for a ticket just filed, which has none until the next refresh', () => {
    expect(render(<LinkedTicketChip ticket={{ ...ticket, column: '' }} asOf={0} noSignal={false} />)).toBe('AAA-12');
  });

  it('draws nothing for a todo with no ticket', () => {
    expect(renderToStaticMarkup(<TicketChip tickets={[]} asOf={0} noSignal={false} />)).toBe('');
  });

  it('says only that the ticket files when you land, where one is filing and none is linked', () => {
    const filing = { project: 'HA', type: 'story' };

    expect(render(<TicketChip tickets={[]} filing={filing} asOf={0} noSignal={false} />)).toBe('Ticket files when you land');
  });

  it('shows the linked ticket, and the words beside it, where one is filing and one is linked', () => {
    const filing = { project: 'HA', type: 'story' };
    const markup = renderToStaticMarkup(<TicketChip tickets={[ticket]} filing={filing} asOf={0} noSignal={false} />);

    expect(markup).toContain('<span class="peck-chip peck-chip--filing">Ticket files when you land</span>');
    expect(markup.match(/class="peck-chip/g)).toHaveLength(2);
    expect(markup.indexOf('AAA-12')).toBeLessThan(markup.indexOf('Ticket files when you land'));
  });

  it('is the linked chip alone where nothing is filing', () => {
    expect(render(<TicketChip tickets={[ticket]} asOf={0} noSignal={false} />)).toBe('AAA-12 · In Progress');
  });
});

describe('<TicketCard>', () => {
  /** The card's words, a space where a tag was, since its parts sit in separate blocks. */
  const said = (markup: string) => markup.replace(/<[^>]+>/g, ' ').replace(/\s+/g, ' ').trim();
  const ticket = { key: 'AAA-12', title: 'Fix the gate', column: 'In Progress', landed: false, waits: true };
  const card = (t: typeof ticket, noSignal = false) => renderToStaticMarkup(<TicketCard ticket={t} asOf={at('09:14')} noSignal={noSignal} zone="UTC" />);

  it('links the key to the ticket on the board, in a new tab, with the title and the column', () => {
    const markup = card(ticket);

    expect(markup).toContain('href="/issues/AAA-12"');
    expect(markup).toContain('target="_blank"');
    expect(markup).toContain('rel="noopener noreferrer"');
    expect(said(markup)).toBe('AAA-12 In Progress Fix the gate');
  });

  it('has no link and no title for a ticket the reader may not see, and says landed where the column would be', () => {
    const markup = card({ key: '', title: '', column: '', landed: true, waits: true });

    expect(markup).not.toContain('<a ');
    expect(said(markup)).toBe('outside your scope landed');
  });

  it('says when it was heard with no signal, and not with signal', () => {
    expect(said(card(ticket, true))).toContain('as of 09:14');
    expect(said(card(ticket))).not.toContain('as of');
  });
});

describe('<FilingCard>', () => {
  it('is a ticket card with the words where a key would be, and no link', () => {
    const markup = renderToStaticMarkup(<FilingCard />);

    expect(markup).toContain('<li class="peck-ticket-card">');
    expect(markup).not.toContain('<a ');
    expect(markup.replace(/<[^>]+>/g, ' ').replace(/\s+/g, ' ').trim()).toBe('Ticket files when you land');
  });
});
