import { Fragment } from 'react';
import { NavLink, useLocation } from 'react-router-dom';
import { Menu } from '@hatch/ui';
import type { MenuTone } from '@hatch/ui';
import { ASSISTANT_ROW, ASSISTANT_WAITING, PECK_ROW, assistantHolding, menuLit, navRows } from '../lib/nav';
import { useMe } from '../lib/useMe';
import { usePeck } from '../lib/usePeck';
import { useHeldRunners, useUnseenReplies } from '../lib/useUnseenReplies';
import { ClockedInRow } from './ClockedInMark';
import { MenuGlyph } from './MenuGlyph';

/**
 * The bar's menu button, and the pages behind it.
 *
 * On a window too narrow for the three menus it holds Track, Agents and Manage
 * under headings. On a phone (`phone`) the bar draws no nav entries at all, so
 * it also leads with the Assistant, Search and Peck, and carries the
 * Assistant's mark - white while a reply waits, amber while a runner is held -
 * and says so in its name. Elsewhere the Assistant's own mark in the bar says
 * that, so this one stays plain.
 *
 * `lib/nav.ts` says what is listed; this only draws it.
 */
export function MainMenu({ tone, phone = false }: { tone: MenuTone; phone?: boolean }) {
  const { me, isAdmin } = useMe();
  const peck = usePeck();
  const replyWaiting = useUnseenReplies() > 0;
  const held = useHeldRunners();
  const holding = held.length > 0;
  const { pathname } = useLocation();

  const rows = navRows(isAdmin, me?.home, peck).filter((row) => phone || row.groupLabel !== null);
  const marked = phone && (holding || replyWaiting);
  const label = !marked ? 'Menu' : holding ? 'Menu, a runner is held' : 'Menu, a reply is waiting';

  return (
    <Menu
      label={label}
      tone={tone}
      align="start"
      active={menuLit(pathname, me?.home, phone)}
      trigger={(props) => (
        <button
          {...props}
          className={`${props.className} hatch-menu-button${marked ? ' hatch-assistant-entry' : ''}`}
          title="Menu"
        >
          <MenuGlyph />
          {marked && (
            <i className={`hatch-assistant-mark${holding ? ' hatch-assistant-mark--held' : ''}`} aria-hidden="true" />
          )}
        </button>
      )}
    >
      <div className="hatch-main-menu">
        {rows.map((row, index) => (
          <Fragment key={row.to}>
            {row.groupLabel !== null && row.groupLabel !== rows[index - 1]?.groupLabel ? (
              <div className="hatch-menu__row">
                <span className="hatch-menu__row-label">{row.groupLabel}</span>
              </div>
            ) : null}
            {row.to === ASSISTANT_ROW.to ? (
              <>
                <Menu.Item
                  as={NavLink}
                  to={row.to}
                  className="hatch-assistant-entry"
                  aria-label={holding ? assistantHolding(held) : replyWaiting ? ASSISTANT_WAITING : undefined}
                >
                  {(holding || replyWaiting) && (
                    <i
                      className={`hatch-assistant-mark${holding ? ' hatch-assistant-mark--held' : ''}`}
                      aria-hidden="true"
                    />
                  )}
                  {row.label}
                </Menu.Item>
                {/* It and Search are both top-level, so no rule would fall between them by itself. */}
                <hr className="hatch-menu__divider" />
              </>
            ) : row.to === PECK_ROW.to ? (
              /* Another app: an anchor that loads a new page in this window,
                 which the board's router never sees. */
              <>
                <Menu.Item href={row.to}>{row.label}</Menu.Item>
                {/* The clocked-in mark, with the Peck row. */}
                <ClockedInRow />
              </>
            ) : (
              <Menu.Item as={NavLink} to={row.to} end={row.end}>
                {row.label}
              </Menu.Item>
            )}
          </Fragment>
        ))}
      </div>
    </Menu>
  );
}
