import { describe, expect, it } from 'vitest';
import appSource from '../App.tsx?raw';
import redirectSource from './readinessRedirect.tsx?raw';
import { ASSISTANT_ROW, BOARD, HOME, HOME_LABEL, NAV, DOCS_ROW, PECK_ROW, activeGroup, homeAddress, homeLabel, isHomeCurrent, menuLit, navFor, navRows } from './nav';
import type { NavEntry } from './nav';

// Excluded on purpose: /issues/:key is reached from a card, and
// /reports/timeline, /reports/cumulative-flow, /reports/changelog,
// /reports/consumption, /reports/activity, /reports/rework, /reports/decisions,
// /reports/wip and /reports/time-split from the Reports index, and
// /changelog from the docs Reference section, never the nav;
// /docs/* is the same page as /docs, for any path under it; / is the logo's and /docs the
// settings menu's, neither a bar entry; /board is the board's own
// address, which Track offers only as a stand-in for Ambitions or Readiness (navFor's home argument), never as a
// NAV row; /settings and * (the
// unknown-route fallback) are not pages a menu lists. :name is /runners'
// nested detail route - the regex below captures a nested <Route>'s path
// literally, with no parent prefix - reached from a RunnerRow, never the nav.
// /ballot is reached from the attention panel, the Ambitions strip and the console, never the nav.
// /design/:slug is reached from the gallery's own rail, and /design itself
// only redirects to its first slug - neither is a bar entry; /design alone
// (below, in NAV) is the row that opens it. /assistant and one conversation of it have no bar entry yet:
// HA-3684 adds it.
const EXCLUDED_ROUTES = new Set([
  '/',
  '/board',
  '/docs',
  '/issues/:key',
  '/reports/timeline',
  '/reports/cumulative-flow',
  '/reports/changelog',
  '/reports/consumption',
  '/reports/activity',
  '/reports/rework',
  '/reports/decisions',
  '/reports/wip',
  '/reports/time-split',
  '/changelog',
  '/bulk',
  // The old Readiness address redirects to /portfolio, so it is no row of its own.
  '/readiness',
  '/ballot',
  '/docs/*',
  '/settings',
  '/design/:slug',
  // A project's ladder is one project's setting, reached from its dialog, not from the bar.
  '/projects/:id/ladder',
  '/assistant',
  '/assistant/:id',
  // One area's page, reached from its open detail on Portfolio.
  '/readiness/products/:id',
  '/readiness/products/:id/next-levels',
  ':name',
  '*',
]);

function routesInApp(): string[] {
  const matches = appSource.matchAll(/<Route path="([^"]+)"/g);
  return Array.from(matches, (match) => match[1]).filter((route) => !EXCLUDED_ROUTES.has(route));
}

function tosInNav(): string[] {
  const tos: string[] = [];
  for (const entry of NAV) {
    if (entry.kind === 'link') tos.push(entry.to);
    else tos.push(...entry.rows.map((row) => row.to));
  }
  return tos;
}

describe('NAV', () => {
  it('names every route in App.tsx exactly once, and names no route App.tsx does not have', () => {
    const routes = routesInApp();
    const tos = tosInNav();

    for (const route of routes) {
      expect(tos.filter((to) => to === route)).toHaveLength(1);
    }
    expect(appSource).toContain(`<Route path="${HOME}"`);
    expect(appSource).toContain('<Route path="/docs"');
    for (const to of tos) {
      expect(routes).toContain(to);
    }
  });

  it('redirects /bulk to Search with bulk edit on, replacing the entry, with the old page gone', () => {
    expect(appSource).toContain('<Route path="/bulk" element={<BulkRedirect />} />');
    expect(appSource).toContain('<Navigate to={bulkRedirectPath(search)} replace />');
    expect(appSource).not.toContain('BulkPage');
  });

  it('redirects /readiness to /portfolio, keeping the query and hash and replacing the entry', () => {
    expect(appSource).toContain('<Route path="/portfolio" element={<ReadinessPage />} />');
    expect(appSource).toContain('<Route path="/readiness" element={<ReadinessRedirect />} />');
    expect(redirectSource).toContain("<Navigate to={{ pathname: '/portfolio', search, hash }} replace />");
  });

  it('redirects /changelog to the report, replacing the entry, with the old page gone', () => {
    expect(appSource).toContain('<Route path="/changelog" element={<Navigate to="/reports/changelog" replace />} />');
    expect(appSource).not.toContain('ChangelogPage');
  });
});

describe('the bar', () => {
  it('shows Search, Track, Agents and Manage and nothing else, for anybody', () => {
    for (const isAdmin of [false, true]) {
      expect(navFor(isAdmin).map((entry) => entry.label)).toEqual(['Search', 'Track', 'Agents', 'Manage']);
    }
  });

  it('has no top-level link to Ambitions or Readiness: both are rows of Track', () => {
    const links = NAV.flatMap((entry) => (entry.kind === 'link' ? [entry.to] : []));
    expect(links).not.toContain('/ambitions');
    expect(links).not.toContain('/portfolio');
  });

  it('has no Ballot entry in the bar or the menu rows, for anybody', () => {
    for (const isAdmin of [false, true]) {
      const tos = navFor(isAdmin).flatMap((entry) => (entry.kind === 'link' ? [entry.to] : entry.rows.map((row) => row.to)));
      expect(tos).not.toContain('/ballot');
      expect(navRows(isAdmin).map((row) => row.to)).not.toContain('/ballot');
    }
  });

  it('marks Search with the icon the bar draws, and carries it on no other row', () => {
    const search = NAV.find((entry) => entry.kind === 'link' && entry.to === '/search');
    expect(search).toMatchObject({ icon: 'search' });
    for (const row of navRows(false)) {
      expect(row).not.toHaveProperty('icon');
    }
  });

  it('has no Board and no Docs entry: the logo is home and the gear holds Docs', () => {
    const tos = tosInNav();
    expect(tos).not.toContain('/');
    expect(tos).not.toContain('/docs');
    expect(HOME).toBe('/');
    expect(HOME_LABEL).toBe('Board');
  });

  it('names the logo for the chosen home screen', () => {
    expect(homeLabel('board')).toBe('Board');
    expect(homeLabel(undefined)).toBe('Board');
    expect(homeLabel('ambitions')).toBe('Ambitions');
    expect(homeLabel('readiness')).toBe('Portfolio');
  });

  it('puts Ambitions, Readiness, Dreams, Pitches, Plan, Reports and History under Track, in that order', () => {
    const track = NAV.find((entry) => entry.kind === 'group' && entry.label === 'Track');
    if (!track || track.kind !== 'group') throw new Error('Track not found');
    expect(track.rows.map((row) => row.to)).toEqual(['/ambitions', '/portfolio', '/dreams', '/pitches', '/plan', '/reports', '/history']);
  });

  it('no longer lists History under Manage', () => {
    const manage = NAV.find((entry) => entry.kind === 'group' && entry.label === 'Manage');
    if (!manage || manage.kind !== 'group') throw new Error('Manage not found');
    expect(manage.rows.map((row) => row.to)).not.toContain('/history');
  });
});

describe('the board has its own address', () => {
  it('is /board, mounted outside HomeRoute so it draws for everybody', () => {
    expect(BOARD).toBe('/board');
    expect(appSource).toContain(`<Route path="${BOARD}" element={<BoardPage />} />`);
  });

  it('leaves the bar exactly as it is for board, for no home and for nobody answered', () => {
    for (const isAdmin of [false, true]) {
      expect(navFor(isAdmin, 'board')).toEqual(navFor(isAdmin));
      expect(navFor(isAdmin, undefined)).toEqual(navFor(isAdmin));
      expect(navRows(isAdmin, 'board')).toEqual(navRows(isAdmin));
    }
  });

  function trackRows(entries: NavEntry[]) {
    const track = entries.find((entry) => entry.kind === 'group' && entry.label === 'Track');
    if (!track || track.kind !== 'group') throw new Error('Track not found');
    return track.rows;
  }

  it('puts Board in Track where Ambitions was for a person who chose Ambitions', () => {
    for (const isAdmin of [false, true]) {
      const bar = navFor(isAdmin, 'ambitions');
      expect(bar.map((entry) => entry.label)).toEqual(['Search', 'Track', 'Agents', 'Manage']);
      const rows = trackRows(bar);
      expect(rows.slice(0, 3).map((row) => row.label)).toEqual(['Board', 'Portfolio', 'Dreams']);
      expect(rows[0]).toEqual({ to: '/board', label: 'Board' });
    }
  });

  it('puts Board in Track where Portfolio was for a person who chose Portfolio', () => {
    for (const isAdmin of [false, true]) {
      const bar = navFor(isAdmin, 'readiness');
      expect(bar.map((entry) => entry.label)).toEqual(['Search', 'Track', 'Agents', 'Manage']);
      const rows = trackRows(bar);
      expect(rows.slice(0, 3).map((row) => row.label)).toEqual(['Ambitions', 'Board', 'Dreams']);
      expect(rows[1]).toEqual({ to: '/board', label: 'Board' });
    }
  });

  it('lists /board and not /portfolio in the menu rows for that person', () => {
    for (const isAdmin of [false, true]) {
      const rows = navRows(isAdmin, 'readiness');
      const tos = rows.map((row) => row.to);
      expect(tos).toContain('/board');
      expect(tos).toContain('/ambitions');
      expect(tos).not.toContain('/portfolio');
      expect(tos.indexOf('/board')).toBe(3);
      expect(rows).toHaveLength(navRows(isAdmin).length);
    }
  });

  it('lists /board and not /ambitions in the menu rows for that person', () => {
    for (const isAdmin of [false, true]) {
      const rows = navRows(isAdmin, 'ambitions');
      const tos = rows.map((row) => row.to);
      expect(tos).toContain('/board');
      expect(tos).not.toContain('/ambitions');
      expect(tos.indexOf('/board')).toBe(2);
      expect(rows).toHaveLength(navRows(isAdmin).length);
    }
  });

  it('names the home page for the chosen home screen', () => {
    expect(homeAddress('ambitions')).toBe('/ambitions');
    expect(homeAddress('readiness')).toBe('/portfolio');
    expect(homeAddress('board')).toBe('/board');
    expect(homeAddress(undefined)).toBe('/board');
  });

  it('lights the logo on the root and on the home page address, and on no other', () => {
    expect(isHomeCurrent('/', 'board')).toBe(true);
    expect(isHomeCurrent('/board', 'board')).toBe(true);
    expect(isHomeCurrent('/Board', undefined)).toBe(true);
    expect(isHomeCurrent('/ambitions', 'board')).toBe(false);
    expect(isHomeCurrent('/', 'ambitions')).toBe(true);
    expect(isHomeCurrent('/ambitions', 'ambitions')).toBe(true);
    expect(isHomeCurrent('/board', 'ambitions')).toBe(false);
    expect(isHomeCurrent('/plan', 'ambitions')).toBe(false);
    expect(isHomeCurrent('/', 'readiness')).toBe(true);
    expect(isHomeCurrent('/portfolio', 'readiness')).toBe(true);
    expect(isHomeCurrent('/ambitions', 'readiness')).toBe(false);
  });
});

describe('Docs', () => {
  it('is the gear\'s row, in neither NAV nor the menu rows, for anybody', () => {
    expect(DOCS_ROW).toEqual({ to: '/docs', label: 'Docs' });
    for (const isAdmin of [false, true]) {
      for (const peck of [false, true]) {
        expect(navRows(isAdmin, undefined, peck).map((row) => row.to)).not.toContain(DOCS_ROW.to);
      }
    }
  });
});

describe('menuLit', () => {
  it('is lit on a group page at either width', () => {
    for (const phone of [false, true]) {
      expect(menuLit('/plan', undefined, phone)).toBe(true);
      expect(menuLit('/runners/x', undefined, phone)).toBe(true);
      expect(menuLit('/projects', undefined, phone)).toBe(true);
    }
  });

  it('is lit on Search and the Assistant only on a phone, whose menu lists them', () => {
    for (const path of ['/search', '/assistant', '/assistant/abc', '/Search']) {
      expect(menuLit(path, undefined, true)).toBe(true);
      expect(menuLit(path, undefined, false)).toBe(false);
    }
  });

  it('is dark on the home page and on a page it does not list', () => {
    for (const phone of [false, true]) {
      for (const path of ['/', '/docs', '/settings', '/issues/HA-1', '/searching']) {
        expect(menuLit(path, undefined, phone)).toBe(false);
      }
      expect(menuLit('/ambitions', 'ambitions', phone)).toBe(false);
    }
  });
});

describe('activeGroup', () => {
  it('finds Agents from any of its rows', () => {
    expect(activeGroup('/runners')?.label).toBe('Agents');
    expect(activeGroup('/runner')?.label).toBe('Agents');
    expect(activeGroup('/playbooks')?.label).toBe('Agents');
  });

  it('finds Manage from an admin-only row', () => {
    expect(activeGroup('/users')?.label).toBe('Manage');
  });

  it('finds Track from Dreams, Pitches, Plan, Reports, History and a report under it', () => {
    for (const path of ['/dreams', '/pitches', '/plan', '/reports', '/reports/timeline', '/history']) {
      expect(activeGroup(path)?.label).toBe('Track');
    }
  });

  it('finds Track from Ambitions, Readiness and every address under them', () => {
    for (const path of ['/ambitions', '/ambitions/x', '/Ambitions/x', '/portfolio', '/portfolio/x']) {
      expect(activeGroup(path)?.label).toBe('Track');
    }
  });

  it('finds Track from a product\u2019s page, which Portfolio opens', () => {
    expect(activeGroup('/readiness/products/7')?.label).toBe('Track');
    expect(activeGroup('/readiness/products/7', 'readiness')?.label).toBe('Track');
  });

  it('leaves Track dark on the home page, where the logo is lit', () => {
    expect(activeGroup('/ambitions', 'ambitions')).toBeNull();
    expect(activeGroup('/portfolio', 'readiness')).toBeNull();
    expect(activeGroup('/board', 'board')).toBeNull();
    expect(activeGroup('/', 'ambitions')).toBeNull();
  });

  it('lights Track on the other page and on the home page sub-pages, and on the board when it stands in', () => {
    expect(activeGroup('/ambitions/x', 'ambitions')?.label).toBe('Track');
    expect(activeGroup('/portfolio', 'ambitions')?.label).toBe('Track');
    expect(activeGroup('/board', 'ambitions')?.label).toBe('Track');
    expect(activeGroup('/board', 'readiness')?.label).toBe('Track');
    expect(activeGroup('/ambitions', 'readiness')?.label).toBe('Track');
  });

  it('does not light Track on the board for a person with no home chosen', () => {
    expect(activeGroup('/board')).toBeNull();
    expect(activeGroup('/board', undefined)).toBeNull();
  });

  it('is null for the board, a top-level link and a page with no group', () => {
    expect(activeGroup('/')).toBeNull();
    expect(activeGroup('/search')).toBeNull();
    expect(activeGroup('/ballot')).toBeNull();
    expect(activeGroup('/issues/HA-1')).toBeNull();
    expect(activeGroup('/docs')).toBeNull();
    expect(activeGroup('/docs/x')).toBeNull();
  });

  it('is null on a string prefix that is not a path segment', () => {
    expect(activeGroup('/importer')).toBeNull();
  });
});

describe('navFor', () => {
  function manage(entries: NavEntry[]) {
    const group = entries.find((entry) => entry.kind === 'group' && entry.label === 'Manage');
    if (!group || group.kind !== 'group') throw new Error('Manage not found');
    return group;
  }

  it('drops the admin-only rows for anybody else', () => {
    const rows = manage(navFor(false)).rows.map((row) => row.to);
    expect(rows).not.toContain('/users');
  });

  it('lists Design after Import and before Users, for anybody', () => {
    for (const isAdmin of [false, true]) {
      const rows = manage(navFor(isAdmin)).rows;
      const design = rows.findIndex((row) => row.to === '/design');
      const imported = rows.findIndex((row) => row.to === '/import');
      expect(design).toBeGreaterThan(-1);
      expect(design).toBeGreaterThan(imported);
      if (isAdmin) {
        const users = rows.findIndex((row) => row.to === '/users');
        expect(design).toBeLessThan(users);
      }
    }
  });

  it('ends Manage with Users, then Chat, for an Admin', () => {
    const rows = manage(navFor(true)).rows.map((row) => row.to);
    expect(rows.slice(-2)).toEqual(['/users', '/chat']);
  });
});

describe('navRows', () => {
  function flatLength(entries: NavEntry[]): number {
    return entries.reduce((sum, entry) => sum + (entry.kind === 'link' ? 1 : entry.rows.length), 0);
  }

  it('puts Assistant and Search first, with no group label, then Track under its heading, Ambitions and Readiness first', () => {
    const rows = navRows(false).slice(0, 9);
    expect(rows).toEqual([
      { to: '/assistant', label: 'Assistant', end: undefined, groupLabel: null },
      { to: '/search', label: 'Search', end: undefined, groupLabel: null },
      { to: '/ambitions', label: 'Ambitions', groupLabel: 'Track' },
      { to: '/portfolio', label: 'Portfolio', groupLabel: 'Track' },
      { to: '/dreams', label: 'Dreams', groupLabel: 'Track' },
      { to: '/pitches', label: 'Pitches', groupLabel: 'Track' },
      { to: '/plan', label: 'Plan', groupLabel: 'Track' },
      { to: '/reports', label: 'Reports', groupLabel: 'Track' },
      { to: '/history', label: 'History', groupLabel: 'Track' },
    ]);
  });

  it('carries every Agents row with the Agents group label, in order', () => {
    const agents = navFor(false).find((entry) => entry.kind === 'group' && entry.label === 'Agents');
    if (!agents || agents.kind !== 'group') throw new Error('Agents not found');

    const rows = navRows(false).filter((row) => row.groupLabel === 'Agents');
    expect(rows.map((row) => row.to)).toEqual(agents.rows.map((row) => row.to));
  });

  it('drops the admin-only Manage rows for anybody else, and keeps them for an Admin', () => {
    const tos = (rows: ReturnType<typeof navRows>) => rows.map((row) => row.to);

    expect(tos(navRows(false))).not.toContain('/users');
    expect(tos(navRows(true))).toContain('/users');
  });

  it('flattens to exactly one row per link and per group row plus the Assistant, with none dropped or duplicated', () => {
    expect(navRows(false)).toHaveLength(1 + flatLength(navFor(false)));
    expect(navRows(true)).toHaveLength(1 + flatLength(navFor(true)));
  });
});

describe('the Assistant', () => {
  it('is the first menu row, whatever the role, home or Peck', () => {
    for (const isAdmin of [false, true]) {
      for (const home of [undefined, 'ambitions', 'readiness'] as const) {
        for (const peck of [false, true]) {
          expect(navRows(isAdmin, home, peck)[0]).toEqual({ ...ASSISTANT_ROW, end: undefined, groupLabel: null });
        }
      }
    }
  });

  it('is left out of navFor, since the bar draws it itself, last', () => {
    for (const isAdmin of [false, true]) {
      expect(navFor(isAdmin, undefined).map((entry) => entry.label)).not.toContain(ASSISTANT_ROW.label);
    }
  });
});

describe('the Peck link', () => {
  it('points at the Peck app, which is not a route of the board', () => {
    expect(PECK_ROW).toEqual({ to: '/peck/', label: 'Peck' });
    const tos = NAV.flatMap((entry) => (entry.kind === 'link' ? [entry.to] : entry.rows.map((row) => row.to)));
    expect(tos).not.toContain(PECK_ROW.to);
  });

  it('is no entry of navFor: the bar draws it as the Peck mark, ahead of the nav', () => {
    for (const isAdmin of [false, true]) {
      for (const home of [undefined, 'ambitions', 'readiness'] as const) {
        const entries = navFor(isAdmin, home);
        expect(entries.map((entry) => (entry.kind === 'link' ? entry.to : entry.label))).not.toContain(PECK_ROW.to);
        expect(entries[entries.length - 1].label).toBe('Manage');
      }
    }
  });

  it('is on the menu rows right after Search, with no group label, only with peck on', () => {
    for (const isAdmin of [false, true]) {
      const rows = navRows(isAdmin, undefined, true);
      expect(rows.slice(1, 3)).toEqual([
        { to: '/search', label: 'Search', end: undefined, groupLabel: null },
        { to: '/peck/', label: 'Peck', end: undefined, groupLabel: null },
      ]);
      expect(rows).toHaveLength(navRows(isAdmin).length + 1);
      expect(navRows(isAdmin).map((row) => row.to)).not.toContain(PECK_ROW.to);
    }
  });
});
