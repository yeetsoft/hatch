import { Fragment, useCallback } from 'react';
import { NavLink, useLocation } from 'react-router-dom';
import { AssistantMark, Menu } from '@hatch/ui';
import type { MenuTone } from '@hatch/ui';
import { ASSISTANT_ROW, ASSISTANT_WAITING, activeGroup, assistantHolding, navFor } from '../lib/nav';
import type { NavEntry } from '../lib/nav';
import { useAssistantPanel } from '../lib/useAssistantPanel';
import { useBarFold } from '../lib/useBarFold';
import { useMe } from '../lib/useMe';
import { useHeldRunners, useUnseenReplies } from '../lib/useUnseenReplies';
import { useWidePanel } from '../lib/viewport';
import { MainMenu } from './MainMenu';
import { SearchGlyph } from './SearchGlyph';

const navLinkClass = ({ isActive }: { isActive: boolean }) =>
  `hatch-menu__trigger hatch-menu__trigger--accent${isActive ? ' hatch-menu__trigger--active' : ''}`;

const ICONS = { search: SearchGlyph };

function NavLinkEntry({ entry }: { entry: Extract<NavEntry, { kind: 'link' }> }) {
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

/** The Assistant, drawn as a mark with no word: on a window wide enough to dock the panel beside the page
    (`useWidePanel`, the same breakpoint the panel itself renders behind) and
    off `/assistant` itself, a toggle for the panel rather than a link to the
    page - its accessible name says whether the panel is open, the way
    ASSISTANT_WAITING already says a reply is waiting. The entry is also what
    Escape gives focus back to, so the panel's provider holds it
    (`registerEntry`). Lit on its own address and every one under it, with a
    white mark while a reply waits, on either branch. With no text to name it,
    its accessible name is always set, and the tooltip says the same. */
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
          : ASSISTANT_ROW.label;
    return (
      <button
        type="button"
        ref={entryRef}
        className={`hatch-menu__trigger hatch-menu__trigger--accent hatch-assistant-entry${panel.open ? ' hatch-menu__trigger--active' : ''}`}
        aria-pressed={panel.open}
        aria-label={label}
        title={ASSISTANT_ROW.label}
        onClick={panel.toggle}
      >
        <AssistantMark paint="bar" />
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
      aria-label={holding ? assistantHolding(held) : waiting ? ASSISTANT_WAITING : ASSISTANT_ROW.label}
      title={ASSISTANT_ROW.label}
    >
      <AssistantMark paint="bar" />
      {(holding || waiting) && (
        <i className={`hatch-assistant-mark${holding ? ' hatch-assistant-mark--held' : ''}`} aria-hidden="true" />
      )}
    </NavLink>
  );
}

/**
 * The app's nav: Search as the magnifying glass, Track, Agents and Manage as
 * menus, with the Assistant's mark right before Search. Where the bar is short
 * of room (lib/barFold.ts) the three menus are one `MainMenu` button instead,
 * and further along Search and the Assistant head its list too.
 * Ambitions and Readiness are the first rows of Track. The board is the logo's,
 * and Docs the settings menu's. For a person who chose Ambitions or Readiness
 * as their home screen the logo is that page's, so a Board row stands in its
 * place in Track. `lib/nav.ts` is the one place to change what it shows or
 * where a page lives; this component only draws whatever that file returns.
 *
 * Rides in the gradient bar's `leading` slot with `tone="accent"` - the
 * component itself does not change, only the tone it is passed and the box it
 * sits in.
 */
export function PrimaryNav({ tone }: { tone: MenuTone }) {
  const { me, isAdmin } = useMe();
  const location = useLocation();
  const lit = activeGroup(location.pathname, me?.home);
  const { groupsFolded, head } = useBarFold();
  const entries = head ? [] : navFor(isAdmin, me?.home).filter((entry) => !groupsFolded || entry.kind === 'link');

  return (
    <nav className="hatch-primary-nav" aria-label="Primary">
      <Menu.Bar className="hatch-primary-nav__bar">
        {entries.map((entry) =>
          entry.kind === 'link' ? (
            <Fragment key={entry.to}>
              {/* Right before the Search glass, so the two marks sit together at the
                  head of the bar. Peck's mark and the clocked-in mark are not here:
                  PeckEntry draws them, ahead of this nav. */}
              {entry.icon === 'search' && <AssistantNavLink />}
              <NavLinkEntry entry={entry} />
            </Fragment>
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
        {/* Where the three menus do not fit, they are behind one button, after the two marks. */}
        {groupsFolded && <MainMenu tone={tone} head={head} />}
      </Menu.Bar>
    </nav>
  );
}
