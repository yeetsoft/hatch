import { useId, type ReactNode } from 'react';
import { ThemeSwitch } from './ThemeSwitch';
import { Menu } from './Menu';
import { GearIcon } from './GearIcon';
/* Inline, in currentColor, rather than an <img> from a public path: this
   package must not know where an app is mounted, and the mark takes the bar's
   own ink (--on-chrome) in both themes with no second file. The geometry is
   ../brand/hatchMark.ts's, which also generates hatch-logo.svg at the
   repository root and every favicon and icon. */
import { HatchMark } from './HatchMark';
import { draw } from '../theme/holiday/draw';
import { useHolidayLook } from '../theme/holiday/context';
import { ornamentOf } from '../theme/holiday/looks';
import { ornamentNodes } from '../theme/holiday/ornament';
import './TopBar.css';

export interface TopBarProps {
  /** The app's own name, and the only text the bar states. Not a tagline: the
      bar says where you are, and the page below says what is on it. */
  appName: string;
  /** Where the logo and name link to: the app's own home. The default is `/`,
      the address that survives an app moving; an app mounted under a path
      passes its own root. */
  homeHref?: string;
  /** The logo link's accessible name, when "what the link goes to" is a better
      name than the app's own. Omitted, the visible name speaks for itself. */
  homeLabel?: string;
  /** Lights the logo link (`aria-current="page"`) when the page showing is the
      one it goes to - the bar is where "you are home" is said once the home
      page has no nav entry of its own. */
  homeCurrent?: boolean;
  /** `measure` caps the bar at `--measure` and centres it, which is every
      app's default. `full` runs it to the window's edges - the hatch app
      passes this because the board under it does too, and carries its
      primary nav in `leading` and the session cluster in `trailing`. */
  width?: 'measure' | 'full';
  /** App-supplied content, after the app name. An environment badge, a
      breadcrumb, a search box - whatever the app needs the bar to carry. */
  leading?: ReactNode;
  /** App-supplied content, before the gear. Account menus, actions. */
  trailing?: ReactNode;
  /** App-supplied rows inside the gear's panel, after the Theme row and a
      divider - Settings, Docs, whatever the app's own install-level menu
      needs. Omitted, the panel is the Theme row alone and no divider. */
  menu?: ReactNode;
  /** A dot on the gear, in a tone, and a note in its name -
      `Settings and theme, 2 questions to answer` - while something the bar has
      folded into the panel is waiting. Omitted, the gear is unmarked and its
      name is `Settings and theme`. */
  menuBadge?: { tone: 'danger' | 'warn' | 'neutral'; note: string };
  /** App-supplied rows at the top of the gear's panel, before the Theme row.
      For what the bar has no room for at the narrowest widths. The app draws
      its own divider after them. */
  menuTop?: ReactNode;
  /** Opens the gear's panel on first render, uncontrolled. For the gallery's
      "open" specimens - see `Menu`'s own `defaultOpen`, which this forwards to. */
  menuDefaultOpen?: boolean;
  className?: string;
}

/**
 * The bar every Hatch app wears. The board and the design gallery render it
 * today; it is in @hatch/ui rather than in the board so that the apps share
 * one bar and not a copy each. It is painted from its own chrome tokens, not from
 * --primary: the bar's ground diverges from the accent fill the buttons use.
 *
 * Three things it deliberately is not:
 *
 * - **Not tall.** It replaced a 32px-padded block with a 32px title and a
 *   subtitle - about 131px of chrome above every page. The bar is 48px: one
 *   row, the height of the control in it. Chrome is not the product.
 * - **Not a page heading.** The app name is a wordmark and renders as a
 *   <span>, so the <h1> stays where the page's own heading is. The <header>
 *   element is the banner landmark; that is the semantics identity needs.
 * - **Not extensible by forking.** An app that needs more in the bar passes
 *   `leading`/`trailing`. Nothing app-specific compiles into this file.
 *
 * The gear is always present and always last, so it is in the same place in
 * both apps: pressing it opens Theme (Auto/Light/Dark) and, when the app
 * passes `menu`, whatever else the install-level menu carries below a
 * divider. That makes a <ThemeProvider> above this component a requirement,
 * not a nicety - useTheme throws without one, which is the loud failure a
 * silently-light toggle is not.
 *
 * **It has a sibling**: `@hatch/ui/standalone/topbar` renders the same bar with
 * DOM calls for the two pages that are not React apps - Swagger UI and the
 * logo export. It imports this file's stylesheet rather than restating it, so
 * a change to TopBar.css reaches both; a change to the *markup* here has to be
 * made there too. That file carries the rule, and the list of what differs.
 */
export function TopBar({
  appName,
  homeHref = '/',
  homeLabel,
  homeCurrent,
  width = 'measure',
  leading,
  trailing,
  menu,
  menuBadge,
  menuTop,
  menuDefaultOpen,
  className,
}: TopBarProps) {
  const uid = `hatch-ornament-${useId().replace(/[^\w-]/g, '')}`;
  const holiday = useHolidayLook();
  const ornament = holiday ? ornamentOf(holiday) : undefined;
  const drawn = ornament && ornamentNodes(ornament, uid);

  return (
    <header className={className ? `hatch-topbar ${className}` : 'hatch-topbar'}>
      {/* A holiday look's texture. First, so everything in the bar paints over it. */}
      {drawn && (
        <div className="hatch-topbar__ornament" aria-hidden="true">
          {drawn.texture && draw(drawn.texture)}
        </div>
      )}
      <Menu.Bar
        as="div"
        className={`hatch-topbar__inner${width === 'full' ? ' hatch-topbar__inner--full' : ''}`}
      >
        <div className="hatch-topbar__side">
          {/* An <a>, so middle-click and "copy link address" work. The mark is
              decoration: the name beside it is the link's accessible name. */}
          <a
            className="hatch-topbar__brand"
            href={homeHref}
            aria-label={homeLabel}
            aria-current={homeCurrent ? 'page' : undefined}
          >
            <HatchMark size={28} gradient="bar" />
            <span className="hatch-topbar__name">{appName}</span>
          </a>
          {leading}
        </div>
        {/* The bar's free space, for a holiday look's picture. Not a side: the fold meter never measures it. */}
        {drawn && (
          <div className="hatch-topbar__room" aria-hidden="true">
            {draw(drawn.picture)}
          </div>
        )}
        <div className="hatch-topbar__side hatch-topbar__side--end">
          {trailing}
          <Menu
            label={menuBadge ? `Settings and theme, ${menuBadge.note}` : 'Settings and theme'}
            tone="accent"
            align="end"
            defaultOpen={menuDefaultOpen}
            trigger={(props) => (
              <button {...props} className={menuBadge ? `${props.className} hatch-menu-badge-host` : props.className}>
                <GearIcon />
                {menuBadge && <i className={`hatch-menu-badge hatch-menu-badge--${menuBadge.tone}`} aria-hidden="true" />}
              </button>
            )}
          >
            {menuTop}
            <div className="hatch-menu__row">
              <span className="hatch-menu__row-label">Theme</span>
              <ThemeSwitch tone="surface" />
            </div>
            {menu ? (
              <>
                <hr className="hatch-menu__divider" />
                {menu}
              </>
            ) : null}
          </Menu>
        </div>
      </Menu.Bar>
    </header>
  );
}
