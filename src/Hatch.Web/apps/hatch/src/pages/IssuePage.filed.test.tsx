import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { FiledSection } from './IssuePage';
import type { Board, Issue } from '../types';

/* No DOM runner, the same reason IssuePage.capabilities.test.tsx gives. */
vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

/* No row is drawn here, so neither the board nor the rest of the issue is read. */
const board = {} as Board;
const issue = (fields: Partial<Issue>) => ({ filedKeys: [], ...fields }) as Issue;

describe('FiledSection', () => {
  it('draws nothing for an issue filed from nothing', () => {
    expect(renderToStaticMarkup(<FiledSection issue={issue({})} board={board} />)).toBe('');
  });

  it('names the pitch an issue was filed from, with no dash beside it', () => {
    const html = renderToStaticMarkup(<FiledSection issue={issue({ pitchId: 12 })} board={board} />);
    const filedFrom = html.slice(0, html.indexOf('Filed (0)'));

    expect(filedFrom).toContain('From pitch 12');
    expect(filedFrom).not.toContain('—');
  });
});
