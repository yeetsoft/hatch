import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { FiledSection } from './IssuePage';
import type { IssueCard, Issue, Status } from '../types';

/* No DOM runner, the same reason IssuePage.capabilities.test.tsx gives. */
vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

/* No row is drawn here, so no card is read. */
const cards = new Map<string, IssueCard>();
const statuses: Status[] = [];
const issue = (fields: Partial<Issue>) => ({ filedKeys: [], ...fields }) as Issue;
const draw = (fields: Partial<Issue>) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <FiledSection issue={issue(fields)} cards={cards} statuses={statuses} />
    </MemoryRouter>,
  );

describe('FiledSection', () => {
  it('draws nothing for an issue filed from nothing', () => {
    expect(draw({})).toBe('');
  });

  it('names the pitch an issue was filed from, with no dash beside it', () => {
    const html = draw({ pitchId: 12 });
    const filedFrom = html.slice(0, html.indexOf('Filed (0)'));

    expect(filedFrom).toContain('pitch 12');
    expect(filedFrom).not.toContain('—');
  });

  it('links the pitch to the Proposals view, showing that one pitch', () => {
    expect(draw({ pitchId: 12 })).toMatch(/<a href="\/portfolio\?filter=has-proposal&amp;pitch=12"[^>]*>pitch 12<\/a>/);
  });
});
