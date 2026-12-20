import { useCallback } from 'react';
import { NavLink, useLocation } from 'react-router-dom';
import { Menu } from '@hatch/ui';
import type { MenuTone } from '@hatch/ui';
import { ASSISTANT_ROW, ASSISTANT_WAITING, PECK_ROW, activeGroup, assistantHolding, navFor } from '../lib/nav';
import type { NavEntry } from '../lib/nav';
import { useAssistantPanel } from '../lib/useAssistantPanel';
import { useMe } from '../lib/useMe';
import { usePeck } from '../lib/usePeck';
import { useHeldRunners, useUnseenReplies } from '../lib/useUnseenReplies';
import { useWidePanel } from '../lib/viewport';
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

/** The Assistant: on a window wide enough to dock the panel beside the page
    (`useWidePanel`, the same breakpoint the panel itself renders behind) and
    off `/assistant` itself, a toggle for the panel rather than a link to the
    page - its accessible name says whether the panel is open, the way
    ASSISTANT_WAITING already says a reply is waiting. The entry is also what
    Escape gives focus back to, so the panel's provider holds it
    (`registerEntry`). Lit on its own address and every one under it, with a
    white mark while a reply waits, on either branch. */
function AssistantNavLink() {
  const held = useHeldRunners();
  const holding = held.length > 0;
  const waiting = useUnseenReplies() > 0;
  const wide = useWidePanel();
  const { pathname } = useLocation();
  const panel = useAssistantPanel();
  const underAssistant = pathname === ASSISTANT_ROW.to || pathname.startsWith(`${ASSISTANT_ROW.to}/`);

  /* A callback ref rather than an effect: this button is replaced each time
     `wide && !underAssistant` flips, and a ref callback follows the live one -
     Escape and Close focus whichever button is on the bar now. A local
     `useCallback` stands between the context's function and the JSX, because
     oxlint's react-compiler pass cannot tell a context-sourced ref callback
     from a `.current` read. */
  const { registerEntry } = panel;
  const entryRef = useCallback((el: HTMLButtonElement | null) => registerEntry(el), [registerEntry]);

  if (wide && !underAssistant) {
    const label = panel.open
      ? holding
        ? `${ASSISTANT_ROW.label}, open, holding ${held.join(' and ')}`
        : waiting
          ? `${ASSISTANT_ROW.label}, open, a reply is waiting`
          : `${ASSISTANT_ROW.label}, open`
      : holding
        ? assistantHolding(held)
        : waiting
          ? ASSISTANT_WAITING
          : undefined;
    return (
      <button
        type="button"
        ref={entryRef}
        className={`hatch-menu__trigger hatch-menu__trigger--accent hatch-assistant-entry${panel.open ? ' hatch-menu__trigger--active' : ''}`}
        aria-pressed={panel.open}
        aria-label={label}
        onClick={panel.toggle}
      >
        {ASSISTANT_ROW.label}
        {(holding || waiting) && (
          <i className={`hatch-assistant-mark${holding ? ' hatch-assistant-mark--held' : ''}`} aria-hidden="true" />
        )}
      </button>
    );
  }

  return (
    <NavLink
      to={ASSISTANT_ROW.to}
      className={(state) => `${navLinkClass(state)} hatch-assistant-entry`}
      aria-label={holding ? assistantHolding(held) : waiting ? ASSISTANT_WAITING : undefined}
    >
      {ASSISTANT_ROW.label}
      {(holding || waiting) && (
        <i className={`hatch-assistant-mark${holding ? ' hatch-assistant-mark--held' : ''}`} aria-hidden="true" />
      )}
    </NavLink>
  );
}

/**
 * The app's nav: Search as the magnifying glass, Track, Agents and Manage as
 * menus, and the Assistant last of all. Ambitions and Readiness are the first
 * rows of Track. The board is the logo's, and Docs the settings menu's. For a
 * person who chose Ambitions or Readiness as their home screen the logo is
 * that page's, so a Board row stands in its place in Track. `lib/nav.ts` is the one place to change what it shows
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
  const lit = activeGroup(location.pathname, me?.home);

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
