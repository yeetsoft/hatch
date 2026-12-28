import { NavLink } from 'react-router-dom';
import { Menu } from '@hatch/ui';
import { DOCS_ROW } from '../lib/nav';
import { useMe } from '../lib/useMe';
import { NavBuild } from './NavBuild';
import { NavLocalPerson } from './NavLocalPerson';
import { NavSetupPrompt } from './NavSetupPrompt';

/**
 * The app's rows in the gear's panel, after Theme: settings, not pages of the
 * nav, so they are the same at every width.
 */
export function GearRows() {
  const { me } = useMe();

  return (
    <>
      <Menu.Item as={NavLink} to="/settings">Settings</Menu.Item>
      <Menu.Item as={NavLink} to={DOCS_ROW.to}>{DOCS_ROW.label}</Menu.Item>
      {/* The line that brings somebody new on, one press from any page.
          Absent from a build stamped with no setup guide. */}
      <NavSetupPrompt />
      {me ? (
        <>
          <hr className="hatch-menu__divider" />
          <div className="hatch-menu__row">
            <NavLocalPerson />
          </div>
        </>
      ) : null}
      <NavBuild />
    </>
  );
}
