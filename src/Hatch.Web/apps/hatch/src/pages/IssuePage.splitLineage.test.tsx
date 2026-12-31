import { readFileSync } from 'node:fs';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it } from 'vitest';
import { SplitLineageLines } from '../components/SplitLineageLines';
import type { SplitLineage } from '../types';

/* The whole page needs a router, a client and a dozen reads, so the lines are drawn from what the page hands
   them, and the page's own source is read for where it draws them. The browser case (BoardParkingLotTests)
   draws the page. */
const source = readFileSync(new URL('./IssuePage.tsx', import.meta.url), 'utf8');
const draw = (lineage?: SplitLineage[]) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <SplitLineageLines lineage={lineage} />
    </MemoryRouter>,
  );

describe('the issue page, split', () => {
  it('says where the rest waits, with the other half linked', () => {
    const html = draw([{ kind: 'to', at: '2026-12-30T09:00:00Z', otherKey: 'AER-40' }]);

    expect(html).toContain('Split on 30 December. The rest waits in <a href="/issues/AER-40" data-discover="true">AER-40</a>.');
  });

  it('says what the new epic was split from, linked the same way', () => {
    expect(draw([{ kind: 'from', at: '2026-12-30T09:00:00Z', otherKey: 'AER-12' }])).toContain(
      'Split from <a href="/issues/AER-12" data-discover="true">AER-12</a>.',
    );
  });

  it('draws a second split as a second line', () => {
    const html = draw([
      { kind: 'to', at: '2026-12-02T09:00:00Z', otherKey: 'AER-40' },
      { kind: 'to', at: '2026-12-30T09:00:00Z', otherKey: 'AER-41' },
    ]);

    expect(html.match(/<p /g)).toHaveLength(2);
  });

  it('says a half the reader may not see exists, with no key and no link', () => {
    const html = draw([{ kind: 'from', at: '2026-12-30T09:00:00Z', otherKey: null }]);

    expect(html).toContain('Split from a ticket you cannot see.');
    expect(html).not.toContain('<a ');
  });

  it('draws nothing for a ticket that was never split', () => {
    expect(draw([])).toBe('');
    expect(draw(undefined)).toBe('');
  });

  it('is drawn from the issue itself, not from it being parked, so a closed ticket keeps its line', () => {
    const at = source.indexOf('<SplitLineageLines lineage={issue.splitLineage} />');

    expect(at).toBeGreaterThan(-1);
    expect(source.slice(source.lastIndexOf('\n', at), at)).not.toMatch(/parked/);
  });
});
