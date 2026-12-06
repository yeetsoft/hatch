import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { PullInDialog } from './PullInDialog';
import type { PullIn } from '../lib/usePullIn';
import type { List } from '../types';

// Presentational: every field PullInDialog reads is a prop on `pullIn`, so a
// test builds the state it wants rather than driving the hook's own effects -
// the same reason CreateRunnerDialog.test.tsx needs no network stub.

function base(overrides: Partial<PullIn> = {}): PullIn {
  return {
    open: true,
    lists: null,
    listKey: '',
    title: '',
    busy: false,
    error: null,
    made: null,
    start: () => {},
    chooseList: () => {},
    setTitle: () => {},
    confirm: () => {},
    close: () => {},
    ...overrides,
  };
}

const LISTS: List[] = [
  { key: 'TODO', name: 'Todo', createdAt: '2026-01-01T00:00:00Z', members: [], myRole: 'member' },
  { key: 'SOMEDAY', name: 'Someday', createdAt: '2026-01-01T00:00:00Z', members: [], myRole: 'member' },
];

describe('PullInDialog', () => {
  it('draws the lists in the select, and the title starting as the issue title', () => {
    const html = renderToStaticMarkup(
      <PullInDialog issueKey="AER-1" pullIn={base({ lists: LISTS, listKey: 'TODO', title: 'a board story' })} />,
    );

    expect(html).toContain('<select');
    expect(html).toContain('>Todo</option>');
    expect(html).toContain('>Someday</option>');
    expect(html).toMatch(/<input value="a board story"/);
  });

  it('a changed title is what the input shows', () => {
    const html = renderToStaticMarkup(
      <PullInDialog issueKey="AER-1" pullIn={base({ lists: LISTS, listKey: 'TODO', title: 'Told Sam' })} />,
    );

    expect(html).toMatch(/<input value="Told Sam"/);
  });

  it('a caller in no list is told so, with a link to Peck, and draws no list or title', () => {
    const html = renderToStaticMarkup(<PullInDialog issueKey="AER-1" pullIn={base({ lists: [] })} />);

    expect(html).toContain('You are in no list');
    expect(html).toContain('AER-1');
    expect(html).toContain('href="/peck/"');
    expect(html).not.toContain('<select');
    expect(html).not.toContain('<input');
  });

  it('success swaps the form for a sentence with a link built from the list and todo keys', () => {
    const html = renderToStaticMarkup(
      <PullInDialog issueKey="AER-1" pullIn={base({ lists: LISTS, made: { listKey: 'TODO', todoKey: 'TODO-7' } })} />,
    );

    expect(html).toContain('href="/peck/lists/TODO/todos/TODO-7"');
    expect(html).not.toContain('<select');
    expect(html).not.toContain('<input');
  });

  it('a refusal shows the server\'s words, and leaves the form drawn', () => {
    const html = renderToStaticMarkup(
      <PullInDialog issueKey="AER-1" pullIn={base({ lists: LISTS, listKey: 'TODO', error: 'there is no AER-1' })} />,
    );

    expect(html).toContain('there is no AER-1');
    expect(html).toContain('<select');
  });

  it('draws nothing while closed', () => {
    expect(renderToStaticMarkup(<PullInDialog issueKey="AER-1" pullIn={base({ open: false })} />)).toBe('');
  });
});
