import { NavLink, useLocation } from 'react-router-dom';
import { Menu } from '@hatch/ui';
import type { MenuTone } from '@hatch/ui';
import { ASSISTANT_ROW, ASSISTANT_WAITING, PECK_ROW, activeGroup, navFor } from '../lib/nav';
import type { NavEntry } from '../lib/nav';
import { useMe } from '../lib/useMe';
import { usePeck } from '../lib/usePeck';
import { useUnseenReplies } from '../lib/useUnseenReplies';
import { ClockedInMark } from './ClockedInMark';
import { SearchGlyph } from './SearchGlyph';

const navLinkClass = ({ isActive }: { isActive: boolean }) =>
  `hatch-menu__trigger hatch-menu__trigger--accent${isActive ? ' hatch-menu__trigger--active' : ''}`;

const ICONS = { search: SearchGlyph };

function NavLinkEntry({ entry }: { entry: Extract<NavEntry, { kind: 'link' }> }) {
  /* Peck is another app, so this is a plain anchor that loads a new page, in
     the same window: never a NavLink (the board's router would claim it), never
     lit as current, and no target or rel. */
  if (entry.to === PECK_ROW.to) {
    return (
      <a href={entry.to} className="hatch-menu__trigger hatch-menu__trigger--accent">
        {entry.label}
      </a>
    );
  }
  if (!entry.icon) {
    return (
      <NavLink to={entry.to} end={entry.end} className={navLinkClass}>
        {entry.label}
      </NavLink>
    );
  }
  const Icon = ICONS[entry.icon];
  return (
    <NavLink to={entry.to} end={entry.end} className={navLinkClass} aria-label={entry.label} title={entry.label}>
      <Icon />
    </NavLink>
  );
}

/** The Assistant, lit on its own address and every one under it, with a white
    mark while a reply waits. */
function AssistantNavLink() {
  const waiting = useUnseenReplies() > 0;
  return (
    <NavLink
      to={ASSISTANT_ROW.to}
      className={(state) => `${navLinkClass(state)} hatch-assistant-entry`}
      aria-label={waiting ? ASSISTANT_WAITING : undefined}
    >
      {ASSISTANT_ROW.label}
      {waiting && <i className="hatch-assistant-mark" aria-hidden="true" />}
    </NavLink>
  );
}

/**
 * The app's nav: Search as the magnifying glass, Ambitions as a word,
 * Track, Agents and Manage as menus, and the Assistant last of all. The
 * board is the logo's, and Docs the settings menu's. For a person who chose
 * Ambitions as their home screen the logo is Ambitions', so a Board word
 * stands in its place. `lib/nav.ts` is the one place to change what it shows
 * or where a page lives; this component only draws whatever that file returns.
 *
 * Rides in the gradient bar's `leading` slot with `tone="accent"` - the
 * component itself does not change, only the tone it is passed and the box it
 * sits in.
 */
export function PrimaryNav({ tone }: { tone: MenuTone }) {
  const { me, isAdmin } = useMe();
  const peck = usePeck();
  const location = useLocation();
  const lit = activeGroup(location.pathname);

  return (
    <nav className="hatch-primary-nav" aria-label="Primary">
      <Menu.Bar>
        {navFor(isAdmin, me?.home, peck).map((entry) =>
          entry.kind === 'link' ? (
            <NavLinkEntry key={entry.to} entry={entry} />
          ) : (
            <Menu key={entry.label} label={entry.label} tone={tone} active={entry.label === lit?.label}>
              {entry.rows.map((row) => (
                <Menu.Item key={row.to} as={NavLink} to={row.to}>
                  {row.label}
                </Menu.Item>
              ))}
            </Menu>
          ),
        )}
        {/* Peck is the last entry, so this sits right after its link. */}
        <ClockedInMark />
        {/* Always last, so its marks are at the far end of the bar. */}
        <AssistantNavLink />
      </Menu.Bar>
    </nav>
  );
}
