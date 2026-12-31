import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { BoardFilters } from './BoardFilters';
import { DEFAULT_FILTER } from '../lib/filter';
import type { CardFilter } from '../lib/filter';
import type { IssueCard, Project } from '../types';

const noop = () => {};

const projects = [
  { key: 'GL', name: 'glasshole' },
  { key: 'HA', name: 'Hatch' },
] as Project[];

function render(
  filter: CardFilter = DEFAULT_FILTER,
  collapsed = false,
  over: {
    scoped?: boolean;
    projects?: Project[];
    cards?: IssueCard[];
    showing?: number;
    doneHorizonHours?: number | null;
  } = {},
) {
  return renderToStaticMarkup(
    <MemoryRouter>
    <BoardFilters
      filter={filter}
      onChange={noop}
      assignees={[]}
      projects={over.projects ?? projects}
      cards={over.cards ?? []}
      showing={over.showing ?? 3}
      doneHorizonHours={over.doneHorizonHours ?? null}
      total={9}
      collapsed={collapsed}
      scoped={over.scoped}
      trailing={<span>trail</span>}
      inSection={<div className="hatch-board-filters-group">in the section</div>}
    />
    </MemoryRouter>,
  );
}

/** What the phone's Filters section holds: from its opening tag to the end. */
const section = (html: string) => html.slice(html.indexOf('hatch-board-filters-more'));
/** The line above it: the search box, the count and the toggle. */
const line = (html: string) => html.slice(0, html.indexOf('hatch-board-filters-more'));

const filed = [{ createdBy: 'Ada' }, { createdBy: 'zoe' }] as IssueCard[];

describe('BoardFilters', () => {
  it('has a short placeholder, so the box can rest narrow', () => {
    expect(render()).toContain('placeholder="Search…"');
  });

  it('has one switch, Needs a person, and neither Needs me nor Blocked', () => {
    const html = render();
    expect(html).toContain('>Needs a person<');
    expect(html).not.toContain('>Needs me<');
    expect(html).not.toContain('>Blocked<');
    expect(html).toContain('title="Cards only a person can move"');
    expect(html).toMatch(/<button[^>]*aria-pressed="false"[^>]*>Needs a person</);
  });

  it('lights Needs a person, counts and offers Reset when it is on', () => {
    const html = render({ ...DEFAULT_FILTER, needsPerson: true });
    expect(html).toMatch(
      /<button[^>]*class="hatch-facet hatch-facet--lit"[^>]*aria-pressed="true"[^>]*>Needs a person</,
    );
    expect(html).toContain('3 of 9');
    expect(html).toContain('aria-label="Reset filters"');
  });

  it('keeps Needs a person inside the Filters section on the phone', () => {
    expect(section(render(DEFAULT_FILTER, true))).toContain('>Needs a person<');
  });

  it('closes the Project chooser on the key and keeps the names in its list', () => {
    const html = render({ ...DEFAULT_FILTER, project: 'GL' });
    const shown = [...html.matchAll(/<span class="hatch-facet__option hatch-facet__option--shown">([^<]*)</g)];
    // Project's, then Contributions' own (All).
    expect(shown.map((m) => m[1])).toEqual(['GL', 'All']);
    expect(html).toContain('>GL — glasshole</option>');
  });

  it('puts Assignee behind a More filters button on desktop, at rest while it is anyone', () => {
    const html = render();
    expect(html).toContain('aria-label="More filters"');
    expect(html).not.toContain('hatch-facet__label">Assignee');
    expect(html).not.toMatch(/hatch-facet--lit hatch-more-filters/);
  });

  it('lights the More filters button, and says why, while the assignee is set', () => {
    const html = render({ ...DEFAULT_FILTER, assignee: 'unassigned' });
    expect(html).toMatch(/hatch-facet hatch-facet--lit hatch-more-filters/);
    expect(html).toContain('title="More filters - Assignee:');
  });

  it('counts and offers the icon Reset for a filter that is only behind the button', () => {
    const html = render({ ...DEFAULT_FILTER, assignee: 'unassigned' });
    expect(html).toContain('3 of 9');
    expect(html).toContain('aria-label="Reset filters"');
    expect(html).toContain('title="Reset filters"');
  });

  it('draws neither count nor Reset at the default', () => {
    const html = render();
    expect(html).not.toContain('3 of 9');
    expect(html).not.toContain('Reset filters');
  });

  it('keeps Assignee inline inside the Filters section on a phone, with no More filters button', () => {
    const html = render(DEFAULT_FILTER, true);
    expect(section(html)).toContain('hatch-facet__label">Assignee');
    expect(html).not.toContain('More filters');
  });

  it('puts Category before Assignee in the Filters section on a phone, and behind More filters on a desktop', () => {
    const phone = render(DEFAULT_FILTER, true);
    const inside = section(phone);
    expect(inside).toContain('hatch-facet__label">Category');
    expect(inside.indexOf('hatch-facet__label">Category')).toBeLessThan(inside.indexOf('hatch-facet__label">Assignee'));
    expect(render()).not.toContain('hatch-facet__label">Category');
  });

  it('counts a chosen category as filtering, and offers Reset', () => {
    const html = render({ ...DEFAULT_FILTER, category: 'bug' });
    expect(html).toContain('Reset filters');
  });

  it('keeps Filed by inside the Filters section on a phone, and not inline on a desktop', () => {
    const phone = render(DEFAULT_FILTER, true, { cards: filed });
    expect(section(phone)).toContain('hatch-facet__label">Filed by');
    const desk = render(DEFAULT_FILTER, false, { cards: filed });
    expect(desk).not.toContain('hatch-facet__label">Filed by');
    expect(desk).toContain('aria-label="More filters"');
    expect(desk).toContain('aria-label="Filed by"');
  });

  it('lights More filters, counts and offers Reset for an empty Filed by', () => {
    const html = render({ ...DEFAULT_FILTER, filedBy: [] }, false, { cards: filed });
    expect(html).toMatch(/hatch-facet hatch-facet--lit hatch-more-filters/);
    expect(html).toContain('3 of 9');
    expect(html).toContain('aria-label="Reset filters"');
  });

  it('reads All in scope under a scope', () => {
    const html = render(DEFAULT_FILTER, false, { scoped: true });
    expect(html).toContain('>All in scope</option>');
    expect(html).not.toContain('>All projects</option>');
  });

  it('reads All projects with no scope', () => {
    const html = render();
    expect(html).toContain('>All projects</option>');
  });

  it('shows no Project facet for one offered project', () => {
    const html = render(DEFAULT_FILTER, false, { projects: [projects[0]] });
    expect(html).not.toContain('hatch-facet__label">Project');
  });

  it('offers Contributions as All, Only and Hidden, closed on All', () => {
    const html = render();
    expect(html).toContain('hatch-facet__label">Contributions');
    expect(html).toContain('>With everything</option>');
    expect(html).toContain('>Alone</option>');
    expect(html).toContain('>Hidden</option>');
    const shown = [...html.matchAll(/<span class="hatch-facet__option hatch-facet__option--shown">([^<]*)</g)];
    expect(shown.map((m) => m[1])).toEqual(['All', 'All']);
  });

  it('lights Contributions, counts and offers Reset once it is not All', () => {
    const html = render({ ...DEFAULT_FILTER, contributions: 'only' });
    expect(html).toContain('3 of 9');
    expect(html).toContain('aria-label="Reset filters"');
    expect(render()).not.toContain('Reset filters');
  });

  it('keeps Contributions inside the phone section', () => {
    const html = render(DEFAULT_FILTER, true);
    expect(section(html)).toContain('hatch-facet__label">Contributions');
  });

  describe('on a phone', () => {
    it('draws the search box and a closed Filters button on one line', () => {
      const html = render(DEFAULT_FILTER, true);
      expect(line(html)).toContain('hatch-board-filters-line');
      expect(line(html)).toContain('aria-label="Search the board"');
      expect(line(html)).toMatch(/<button[^>]*aria-expanded="false"[^>]*>Filters<\/button>/);
      expect(html).not.toContain('<details');
    });

    it('ties the button to a section that starts hidden', () => {
      const html = render(DEFAULT_FILTER, true);
      const id = html.match(/aria-controls="([^"]+)"/)![1];
      expect(html).toMatch(new RegExp(`<div id="${id.replace(/[:]/g, '\\$&')}" class="hatch-board-filters-more" hidden="">`));
    });

    it('keeps the line to the search box and the button when nothing is set', () => {
      const html = line(render(DEFAULT_FILTER, true));
      expect(html).not.toContain('hatch-filter-count');
      expect(html).not.toContain('hatch-facet--lit');
      expect(html).not.toContain('Needs a person');
    });

    it('tints the button and draws the count on the line while filtering, and keeps Reset in the section', () => {
      const html = render({ ...DEFAULT_FILTER, needsPerson: true }, true);
      expect(line(html)).toMatch(/<button[^>]*class="hatch-facet hatch-facet--lit hatch-board-filters-toggle"/);
      expect(line(html)).toContain('3 of 9');
      expect(section(html)).not.toContain('3 of 9');
      expect(line(html)).not.toContain('Reset filters');
      expect(section(html)).toContain('aria-label="Reset filters"');
    });

    it('draws what the page puts in the section after the filters, and not the trailing controls', () => {
      const html = render(DEFAULT_FILTER, true);
      expect(section(html)).toContain('in the section');
      expect(section(html).indexOf('in the section')).toBeGreaterThan(section(html).indexOf('>Needs a person<'));
      expect(html).not.toContain('trail');
    });

    it('is a plain row on a desktop, with trailing at its end and nothing held back', () => {
      const html = render();
      expect(html).not.toContain('hatch-board-filters-more');
      expect(html).not.toContain('hatch-board-filters-toggle');
      expect(html).not.toContain('in the section');
      expect(html).toContain('<span>trail</span>');
    });
  });

  describe('Open in Search', () => {
    const open = (html: string) => html.match(/<a [^>]*hatch-filter-open-search[^>]*>Open in Search<\/a>/)?.[0] ?? '';

    it('is not drawn with no filter set', () => {
      expect(render()).not.toContain('Open in Search');
      expect(render(DEFAULT_FILTER, true)).not.toContain('Open in Search');
    });

    it('is not drawn when the filter shows no card', () => {
      expect(render({ ...DEFAULT_FILTER, types: [] }, false, { showing: 0 })).not.toContain('Open in Search');
      expect(render({ ...DEFAULT_FILTER, filedBy: [] }, false, { showing: 0 })).not.toContain('Open in Search');
    });

    it('links to the filter as HQL, from the board, with a tooltip', () => {
      const link = open(render({ ...DEFAULT_FILTER, types: ['bug'], query: 'cert' }));
      expect(link).toContain('href="/search?q=type+%3D+bug+and+title+%7E+%22cert%22&amp;from=board"');
      expect(link).toContain('title="Open these in Search."');
    });

    it('carries the Done fold', () => {
      const link = open(render({ ...DEFAULT_FILTER, types: ['bug'] }, false, { doneHorizonHours: 48 }));
      expect(decodeURIComponent(link.replace(/\+/g, ' '))).toContain('closed >= -48h');
    });

    it('names what stays behind, one left each, in the tooltip', () => {
      const link = open(render({ ...DEFAULT_FILTER, needsPerson: true }));
      expect(link).toContain('href="/search?from=board&amp;left=needs-person"');
      expect(link).not.toContain('q=');
      expect(link).toContain('Needs a person stays behind: Search cannot ask the work queue.');
    });

    it('is the last thing in the desktop row\'s controls, after Reset and before trailing', () => {
      const html = render({ ...DEFAULT_FILTER, needsPerson: true });
      expect(html.indexOf('Open in Search')).toBeGreaterThan(html.indexOf('aria-label="Reset filters"'));
      expect(html.indexOf('Open in Search')).toBeLessThan(html.indexOf('<span>trail</span>'));
    });

    it('is inside the phone section, after Reset and before what the page adds', () => {
      const html = render({ ...DEFAULT_FILTER, needsPerson: true }, true);
      expect(line(html)).not.toContain('Open in Search');
      expect(section(html).indexOf('Open in Search')).toBeGreaterThan(section(html).indexOf('aria-label="Reset filters"'));
      expect(section(html).indexOf('Open in Search')).toBeLessThan(section(html).indexOf('in the section'));
    });
  });
});
