import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it, vi } from 'vitest';
import type { ShownTodo } from '../keep';
import type { TodoComment } from '../keep/types';

// `renderMarkdown` wraps DOMPurify, which needs a real `window`: stood in for, as in `TodoPage.test.tsx`.
vi.mock('../lib/renderMarkdown', () => ({
  renderMarkdown: (source: string) => `<p>${source.replace(/<script[^>]*>.*?<\/script>/gi, '')}</p>`,
}));

const { DraftCard } = await import('./DraftCard');

const draft: TodoComment = { id: 4, author: 'mary-agent', body: 'Hi Dana<script>steal()</script>', kind: 'draft', createdAt: '2026-12-05T09:00:00Z' };

const todo: ShownTodo = {
  key: 'TODO-3',
  title: 'Tell Dana',
  state: 'open',
  inInbox: true,
  askedBy: null,
  source: null,
  dueAt: null,
  assignee: null,
  createdAt: '2026-12-01T09:00:00Z',
  closedAt: null,
  tickets: [],
  comments: [draft],
  events: [],
};

const members = [{ personId: 'p1', name: 'Mary', role: 'owner', agent: 'mary-agent' }];

const card = (ownerName: string) => renderToStaticMarkup(<DraftCard todo={todo} comment={draft} members={members} ownerName={ownerName} />);

describe('<DraftCard>', () => {
  it('says it is a draft from the reader’s agent, not sent, with a mark hidden from a screen reader', () => {
    const markup = card('Mary');

    expect(markup).toContain('<span>Draft from your agent · not sent</span>');
    expect(markup).toMatch(/<svg class="peck-draft-mark"[^>]*aria-hidden="true"/);
  });

  it('names whose agent to another member of the list', () => {
    expect(card('Theo')).toContain('Draft from Mary’s agent · not sent');
  });

  it('draws the text as a comment’s is drawn, sanitised', () => {
    const markup = card('Mary');

    expect(markup).toContain('<p>Hi Dana</p>');
    expect(markup).not.toContain('steal');
  });

  it('has one button, Copy, whose spoken name says what it copies, and nothing that sends', () => {
    const markup = card('Mary');

    expect(markup.match(/<button/g)).toHaveLength(1);
    expect(markup).toContain('<button type="button" class="peck-draft-copy">Copy<span class="peck-sr-only"> draft</span></button>');
    expect(markup).not.toMatch(/<a |mailto:|<form/);
  });

  it('has its status in place before there is anything to say', () => {
    expect(card('Mary')).toContain('<p role="status" class="peck-sr-only"></p>');
  });
});
