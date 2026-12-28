import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import type { ReactNode } from 'react';
import type { ConversationReceipt } from '../types';
import { AssistantReceipt, TicketsTouched } from './AssistantReceipt';

const draw = (node: ReactNode) => renderToStaticMarkup(<MemoryRouter>{node}</MemoryRouter>);

const receipt = (over: Partial<ConversationReceipt> = {}): ConversationReceipt => ({
  id: 1,
  turnId: 't1',
  verb: 'Filed',
  issueKey: 'DEMO-7',
  type: 'story',
  title: 'Receipts and tickets touched',
  at: '2026-03-01T12:00:00Z',
  ...over,
});

describe('AssistantReceipt', () => {
  it('shows the verb, the type, the key as a link, and the title', () => {
    const html = draw(<ul><AssistantReceipt receipt={receipt()} /></ul>);

    expect(html).toContain('>Filed<');
    expect(html).toContain('hatch-type-badge');
    expect(html).toContain('>story</span>');
    expect(html).toContain('href="/issues/DEMO-7"');
    expect(html).toContain('>DEMO-7</a>');
    expect(html).toContain('Receipts and tickets touched');
  });

  it('draws the title as text, never as markup', () => {
    const html = draw(<ul><AssistantReceipt receipt={receipt({ title: '<img src=x onerror=alert(1)>' })} /></ul>);

    expect(html).not.toContain('<img');
    expect(html).toContain('&lt;img');
  });
});

describe('TicketsTouched', () => {
  it('draws one linked row per ticket with the last verb', () => {
    const html = draw(
      <TicketsTouched
        touched={[
          { issueKey: 'DEMO-9', type: 'bug', title: 'Nine', verb: 'Moved' },
          { issueKey: 'DEMO-7', type: 'story', title: 'Seven', verb: 'Filed' },
        ]}
      />,
    );

    expect(html).toContain('Tickets it touched');
    expect(html.match(/<li /g)).toHaveLength(2);
    expect(html).toContain('href="/issues/DEMO-9"');
    expect(html).toContain('href="/issues/DEMO-7"');
    expect(html.indexOf('DEMO-9')).toBeLessThan(html.indexOf('DEMO-7'));
  });

  it('draws nothing where none was touched', () => {
    expect(draw(<TicketsTouched touched={[]} />)).toBe('');
  });
});
