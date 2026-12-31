import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { ParkedList, WipBands } from './WipBands';
import type { WipRun } from '../lib/wip';
import type { Wip, WipSlice } from '../types';

const wipSlice = (over: Partial<WipSlice> = {}): WipSlice => ({
  types: ['story', 'bug'],
  limit: 5,
  perRunner: null,
  runners: null,
  load: 3,
  claimedInbound: 0,
  parked: 0,
  parkedIssues: [],
  ...over,
});

const section = (over: Partial<Wip> = {}): Wip => ({
  statusIds: [2, 3],
  slices: [wipSlice(), wipSlice({ types: ['epic'], limit: null, load: 0 })],
  ...over,
});

const render = (runs: WipRun[], sec: Wip | null, loads: number[]) =>
  renderToStaticMarkup(<WipBands runs={runs} section={sec} loads={loads} />);

describe('WipBands', () => {
  it('draws one band at rest, tinted room, spanning the run', () => {
    const html = render([{ start: 2, statusIds: [2, 3] }], section(), [3, 0]);

    expect(html).toContain('WIP 3 of 5');
    expect(html).toContain('hatch-wip-band hatch-wip-room');
    expect(html).not.toContain('hatch-wip-preview');
    expect(html).toContain('grid-column:3 / span 2');
  });

  it('carries how a multiple was reached in the band text', () => {
    const html = render(
      [{ start: 2, statusIds: [2, 3] }],
      section({ slices: [wipSlice({ limit: 30, perRunner: 3, runners: 10, load: 24 }), wipSlice({ types: ['epic'], limit: null, load: 0 })] }),
      [24, 0],
    );

    expect(html).toContain('WIP 24 of 30 (3 × 10 runners)');
  });

  it('draws a preview, tinted and dashed, when a limited slice differs from its own load', () => {
    const html = render([{ start: 2, statusIds: [2, 3] }], section({ slices: [wipSlice({ load: 3 }), wipSlice({ types: ['epic'], limit: null, load: 0 })] }), [4, 0]);

    expect(html).toContain('WIP 4 of 5');
    expect(html).toContain('hatch-wip-tight');
    expect(html).toContain('hatch-wip-preview');
  });

  it('draws two bands with the same text for a split section', () => {
    const html = render(
      [
        { start: 1, statusIds: [2] },
        { start: 3, statusIds: [3] },
      ],
      section(),
      [3, 0],
    );

    expect(html.match(/WIP 3 of 5/g)).toHaveLength(2);
  });

  it('draws nothing with no section', () => {
    expect(render([{ start: 0, statusIds: [2] }], null, [3, 0])).toBe('');
  });

  it('draws nothing with no runs', () => {
    expect(render([], section(), [3, 0])).toBe('');
  });

  it('reads both slices when both are limited', () => {
    const html = render(
      [{ start: 2, statusIds: [2, 3] }],
      section({ slices: [wipSlice({ limit: 5, load: 3 }), wipSlice({ types: ['epic'], limit: 2, load: 1 })] }),
      [3, 1],
    );

    expect(html).toContain('WIP 3 of 5 · epics and work tickets with children 1 of 2');
  });

  it('tints by the tighter of two limited slices', () => {
    const html = render(
      [{ start: 2, statusIds: [2, 3] }],
      section({ slices: [wipSlice({ limit: 5, load: 3 }), wipSlice({ types: ['epic'], limit: 2, load: 2 })] }),
      [3, 2],
    );

    expect(html).toContain('hatch-wip-full');
  });

  it('draws nothing when no slice has a limit', () => {
    const html = render(
      [{ start: 2, statusIds: [2, 3] }],
      section({ slices: [wipSlice({ limit: null }), wipSlice({ types: ['epic'], limit: null })] }),
      [3, 0],
    );

    expect(html).toBe('');
  });

  it('draws plain on-the-way text with no parenthetical to open when nothing is parked', () => {
    const html = render([{ start: 2, statusIds: [2, 3] }], section({ slices: [wipSlice({ claimedInbound: 1 }), wipSlice({ types: ['epic'], limit: null })] }), [3, 0]);

    expect(html).toContain('WIP 3 of 5 (1 on the way)');
    expect(html).not.toContain('hatch-wip-aside');
  });

  it('shows the parenthetical, joining on-the-way and parked, once parked is above zero', () => {
    const html = render(
      [{ start: 2, statusIds: [2, 3] }],
      section({ slices: [wipSlice({ claimedInbound: 1, parked: 8, parkedIssues: [{ key: 'AER-1', title: 'Tidy the shelf', why: 'it is human work' }] }), wipSlice({ types: ['epic'], limit: null })] }),
      [3, 0],
    );

    expect(html).toContain('WIP 3 of 5');
    expect(html).toContain('hatch-wip-aside');
    expect(html).toContain('tabindex="0"');
    expect(html).toContain('(1 on the way, 8 exempt)');
  });

  it('draws the trigger span only once parked is above zero', () => {
    const html = render([{ start: 2, statusIds: [2, 3] }], section({ slices: [wipSlice({ parked: 0 }), wipSlice({ types: ['epic'], limit: null })] }), [3, 0]);

    expect(html).not.toContain('hatch-wip-aside');
  });
});

/* The list a slice's callout opens - its own component, since the callout
   around it draws nothing while closed (open is always false under
   renderToStaticMarkup), so it is read directly here instead. */
describe('ParkedList', () => {
  const renderList = (slice: WipSlice) => renderToStaticMarkup(<MemoryRouter>{<ParkedList slice={slice} />}</MemoryRouter>);

  it('lists each parked issue the reader may see, its key linked, title and why', () => {
    const html = renderList(
      wipSlice({
        parked: 2,
        parkedIssues: [
          { key: 'AER-1', title: 'Tidy the shelf', why: 'it is human work' },
          { key: 'AER-2', title: 'Sweep the board', why: 'it is human work' },
        ],
      }),
    );

    expect(html).toContain('href="/issues/AER-1"');
    expect(html).toContain('AER-1');
    expect(html).toContain('Tidy the shelf - it is human work');
    expect(html).toContain('href="/issues/AER-2"');
    expect(html).toContain('Sweep the board - it is human work');
  });

  it('ends the list with a count of the parked issues past what the reader may see', () => {
    const html = renderList(wipSlice({ parked: 8, parkedIssues: [{ key: 'AER-1', title: 'Tidy the shelf', why: 'it is human work' }] }));

    expect(html).toContain('7 more outside your scope');
  });

  it('names no hidden count when every parked issue is named', () => {
    const html = renderList(wipSlice({ parked: 1, parkedIssues: [{ key: 'AER-1', title: 'Tidy the shelf', why: 'it is human work' }] }));

    expect(html).not.toContain('more outside your scope');
  });
});
