import type { Me } from '../types';

export interface NavRow {
  to: string;
  label: string;
  /** Exact-match only, the way NavLink's own `end` works: without it a link to
      "/" would also light on every other route. */
  end?: boolean;
  adminOnly?: boolean;
  /** The bar draws this row as a glyph instead of its label; the phone menu
      and the console never read it. */
  icon?: 'search';
}

export interface NavGroup {
  label: string;
  rows: NavRow[];
}

export type NavEntry = ({ kind: 'link' } & NavRow) | ({ kind: 'group' } & NavGroup);

/**
 * Every page the primary nav shows, and the one place it lists them.
 *
 * This is the file that changes when a page moves from one menu to the other,
 * or gets a new name: one line, not a hunt through App.tsx and PrimaryNav.tsx
 * for every place the old label was written.
 */
export const NAV: NavEntry[] = [
  { kind: 'link', to: '/search', label: 'Search', icon: 'search' },
  {
    kind: 'group',
    label: 'Track',
    // The aims and where they stand, how the work is going, and what happened
    // to it: the plan ahead, the measures of flow, and the record behind both.
    rows: [
      { to: '/ambitions', label: 'Ambitions' },
      { to: '/readiness', label: 'Readiness' },
      { to: '/dreams', label: 'Dreams' },
      { to: '/pitches', label: 'Pitches' },
      { to: '/plan', label: 'Plan' },
      { to: '/reports', label: 'Reports' },
      { to: '/history', label: 'History' },
    ],
  },
  {
    kind: 'group',
    label: 'Agents',
    // Pages about the loop rather than about the board: what it is doing, what
    // it is told, what it cost, and how to join it.
    rows: [
      { to: '/runners', label: 'Runners' },
      { to: '/playbooks', label: 'Playbooks' },
      { to: '/leaderboard', label: 'Leaderboard' },
      { to: '/goose', label: 'Goose' },
      { to: '/runner', label: 'Get the runner' },
    ],
  },
  {
    kind: 'group',
    label: 'Manage',
    // Pages about the board's shape and data: what it looks like, what comes
    // into it, what changes in bulk, and last the operator's own controls.
    rows: [
      { to: '/projects', label: 'Projects' },
      { to: '/statuses', label: 'Statuses' },
      { to: '/import', label: 'Import' },
      { to: '/design', label: 'Design' },
      // Admin only, and only where the wall gives anybody a role.
      { to: '/users', label: 'Users', adminOnly: true },
      { to: '/chat', label: 'Chat', adminOnly: true },
    ],
  },
];

/** The root address: the page a person chose as home, which the logo links
    to. `HOME_LABEL` is the logo's accessible name for a person whose home is
    the board. */
export const HOME = '/';
export const HOME_LABEL = 'Board';

/** The board's own address, which draws it for everybody whatever their home
    screen. */
export const BOARD = '/board';

/** The Board row of the Track menu, offered in the place of the page a person
    chose as home: the logo goes there for them, so Track offers the board. */
const BOARD_ROW: NavRow = { to: BOARD, label: HOME_LABEL };

/** The link to Peck, a separate app at its own address. It is not in `NAV`:
    that list is held to the board's own routes, and Peck is not one. The bar
    draws it as the Peck mark (`PeckEntry`), ahead of the nav, and the phone
    menu lists it by name (`navRows`). Either way it is a plain anchor, so the
    page loads fresh and the board's router never sees it. */
export const PECK_ROW: NavRow = { to: '/peck/', label: 'Peck' };

/** The Assistant: a mark right after Search in the bar, and first in the phone
    menu. It is not in `NAV` or `navFor`: the bar draws it itself, after the
    Search link, and the phone menu's `navRows` adds it, so listing it there
    would double it. */
export const ASSISTANT_ROW: NavRow = { to: '/assistant', label: 'Assistant' };

/** The Assistant entry's accessible name while a reply waits to be seen. */
export const ASSISTANT_WAITING = 'Assistant, a reply is waiting';

/** The Assistant entry's accessible name while one or more runners are held. */
export const assistantHolding = (runners: string[]): string => `Assistant, holding ${runners.join(' and ')}`;

/** The pages other than the board a person can choose as home: where the logo
    goes, and what it is called. One table, so a new home page is one line. */
const HOMES: Record<'ambitions' | 'readiness', { to: string; label: string }> = {
  ambitions: { to: '/ambitions', label: 'Ambitions' },
  readiness: { to: '/readiness', label: 'Readiness' },
};

const chosenHome = (home?: Me['home']) => (home === 'ambitions' || home === 'readiness' ? HOMES[home] : null);

/** The address of the page `home` names: `/ambitions` or `/readiness` for a
    person who chose one, the board's own address for anybody else. */
export function homeAddress(home?: Me['home']): string {
  return chosenHome(home)?.to ?? BOARD;
}

/** Whether the logo is lit at `pathname`: on the root, and on the home page's
    own address. Compared lower-case, as `matches` does. */
export function isHomeCurrent(pathname: string, home?: Me['home']): boolean {
  const path = pathname.toLowerCase();
  return path === HOME || path === homeAddress(home);
}

/** The logo's accessible name for a person whose home screen is `home`:
    `Ambitions` or `Readiness` for a person who chose one on Settings,
    `Board` for anybody else, including nobody answered yet. */
export function homeLabel(home?: Me['home']): string {
  return chosenHome(home)?.label ?? HOME_LABEL;
}

/** Rows the phone menu lists that the desktop bar does not. Docs is one: on
    the desk it is a row of the settings menu, which the phone has no room to
    repeat. Listed last, under no heading. */
export const PHONE_ONLY: NavRow[] = [{ to: '/docs', label: 'Docs' }];

/** `row`, or the Board row where `row` is the page `home` names. */
const standIn = (row: NavRow, home?: Me['home']): NavRow => (row.to === chosenHome(home)?.to ? BOARD_ROW : row);

/** `NAV`, with the admin-only rows dropped for anybody else, and a group left
    with nothing in it dropped along with them - a menu never opens on
    nothing. For a person whose `home` is Ambitions or Readiness, a Board row
    stands in that page's place in Track: the logo is their way to it. */
export function navFor(isAdmin: boolean, home?: Me['home']): NavEntry[] {
  return NAV.map((entry): NavEntry | null => {
    if (entry.kind === 'link') return entry;
    const swapped = entry.rows.map((row) => standIn(row, home));
    const rows = isAdmin ? swapped : swapped.filter((row) => !row.adminOnly);
    return rows.length > 0 ? { ...entry, rows } : null;
  }).filter((entry): entry is NavEntry => entry !== null);
}

export interface NavRowFlat {
  to: string;
  label: string;
  end?: boolean;
  /** The group this row came from, or null for a top-level link - nothing to
      head it with. */
  groupLabel: string | null;
}

/** `navFor(isAdmin, home)`, flattened to one row per entry: a top-level link keeps
    its place with no heading, and a group's rows each carry that group's
    label, so the phone menu can draw a heading exactly where the label
    changes. The Assistant leads them all, under no heading. */
export function navRows(isAdmin: boolean, home?: Me['home'], peck = false): NavRowFlat[] {
  const bar = navFor(isAdmin, home).flatMap((entry): NavRowFlat[] =>
    entry.kind === 'link'
      ? [{ to: entry.to, label: entry.label, end: entry.end, groupLabel: null }]
      : entry.rows.map((row) => ({ to: row.to, label: row.label, groupLabel: entry.label })),
  );
  // Peck leads the phone-only run, just before Docs, under the rule that
  // already sets that run apart from the groups above it.
  const phoneOnly = [...(peck ? [PECK_ROW] : []), ...PHONE_ONLY];
  const topLevel = (row: NavRow): NavRowFlat => ({ to: row.to, label: row.label, end: row.end, groupLabel: null });
  return [topLevel(ASSISTANT_ROW), ...bar, ...phoneOnly.map(topLevel)];
}

function matches(pathname: string, to: string): boolean {
  const path = pathname.toLowerCase();
  const target = to.toLowerCase();
  return path === target || path.startsWith(`${target}/`);
}

/** The group holding the page at `pathname`, by NavLink's own rule - equal, or
    equal up to a following "/", ignoring case - so a trigger and its marked
    row never disagree. Gated rows still count, so an Admin reaching a Manage
    page by URL still lights Manage. Top-level links are never a match, and
    neither is the root (`HOME`). Ambitions and Readiness are rows of Track, so
    they light it - except on the person's own home page, which the logo lights
    instead. Where `home` names one of them, the board is that row's stand-in
    and lights Track the same way. */
export function activeGroup(pathname: string, home?: Me['home']): NavGroup | null {
  if (isHomeCurrent(pathname, home)) return null;
  for (const entry of NAV) {
    if (entry.kind !== 'group') continue;
    // A row and its stand-in both count: the home page's own sub-pages still
    // belong to Track, though its row now reads Board.
    if (entry.rows.some((row) => matches(pathname, row.to) || matches(pathname, standIn(row, home).to))) return entry;
  }
  return null;
}
