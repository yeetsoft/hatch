import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { ShownList } from '../keep';
import { ListSwitcher } from './ListSwitcher';

const now = new Date('2026-12-05T12:00:00Z');

describe('<ListSwitcher>', () => {
  const lists = [{ key: 'A', full: { name: 'Apple', open: [], closed: [], todayAfterKey: null } }] as unknown as ShownList[];
  const markup = renderToStaticMarkup(<ListSwitcher name="Apple" currentKey="A" lists={lists} now={now} />);

  it('is a button carrying the name and a chevron, that says it is shut and opens a dialog', () => {
    expect(markup).toMatch(/<button[^>]*class="peck-list-switcher"[^>]*aria-expanded="false"[^>]*aria-haspopup="dialog"/);
    expect(markup).toContain('<span class="peck-list-switcher-name">Apple</span>');
    expect(markup).toContain('<svg');
  });

  it('draws no sheet until pressed, and so no New list either', () => {
    expect(markup).not.toContain('<dialog');
    expect(markup).not.toContain('New list');
  });
});
