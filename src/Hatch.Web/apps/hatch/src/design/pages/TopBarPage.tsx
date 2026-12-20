import { NavLink } from 'react-router-dom';
import { AssistantMark, Badge, Button, HatchMark, Menu, TopBar } from '@hatch/ui';
import { PeckMark } from '@hatch/ui/peckMarkIcon';
import { GalleryPage, GallerySection, PhoneFrame } from '../components/Gallery';

/* Every bar on this page is the real component, wired to the real theme: click
   a specimen's Light and the whole gallery goes light, because there is one
   theme and this is its control. The app-switcher links really do leave for the
   picker, for the same reason - a specimen that mocks the behaviour is a
   specimen that can be wrong about it.

   The <header> each <TopBar> renders is nested inside this page's <article>,
   so none of them is a second banner landmark. Only the app's own bar, above
   the page, is one. */

/* Board and Plan, drawn the way PrimaryNav.tsx draws them: a plain link
   wearing the same accent trigger a Menu draws for itself, so the two read as
   one row of controls. Restated here rather than imported, because this page
   is the design system's own and must not depend on the hatch app's. */
const navLinkClass = ({ isActive }: { isActive: boolean }) =>
  `hatch-menu__trigger hatch-menu__trigger--accent${isActive ? ' hatch-menu__trigger--active' : ''}`;

export function TopBarPage() {
  return (
    <GalleryPage
      title="Top bar"
      blurb="The bar every Hatch app wears: where you are, the logo that links home, and the theme. One row, 48px, and nothing else."
    >
      <GallerySection
        title="At phone width"
        note="An iframe, not a narrowed box - the same reason Modal's and Table's phone specimens are. Both themes: toggle the switch on this page and the frame follows, same as any other specimen here."
      >
        <PhoneFrame slug="top-bar" title="Top bar at phone width" />
      </GallerySection>

      <GallerySection
        title="As it ships"
        note="What the hatch app renders: the Peck mark, then PrimaryNav, in leading, wearing the same accent-tone triggers the gear itself does, New issue and the session cluster - the battery and the attention control, stood in for here with a Badge - in trailing. It passes width full, below, so the bar reaches the same edges the board under it does; the auth app leaves the default and gets a centred, --measure-capped bar instead. Board is forced active here (the page this specimen actually renders on is not `/color`), Plan sits at rest, and Agents is forced open with defaultOpen, so a resting link, the active link and an open menu are all on the bar at once. Hover any of them to see the hover paint live."
      >
        <div className="design-stage">
          <TopBar
            appName="Hatch"
            width="full"
            leading={
              <>
                <a
                  href="/"
                  className="hatch-menu__trigger hatch-menu__trigger--accent hatch-peck-mark"
                  aria-label="Peck"
                  title="Peck"
                >
                  <PeckMark size={29} paint="bar" />
                </a>
                <nav aria-label="Primary">
                  <Menu.Bar>
                    <NavLink
                      to="/design/color"
                      end
                      className="hatch-menu__trigger hatch-menu__trigger--accent hatch-menu__trigger--active"
                    >
                      Board
                    </NavLink>
                    <NavLink to="/design/type" className={navLinkClass}>Plan</NavLink>
                    <Menu label="Agents" tone="accent" defaultOpen>
                      <Menu.Item href="/">Runners</Menu.Item>
                      <Menu.Item href="/">Playbooks</Menu.Item>
                    </Menu>
                    <Menu label="Manage" tone="accent">
                      <Menu.Item href="/">Projects</Menu.Item>
                      <Menu.Item href="/">Statuses</Menu.Item>
                    </Menu>
                  </Menu.Bar>
                </nav>
              </>
            }
            trailing={
              <>
                {/* New issue, restated the way the nav links above are: the
                    app's own class, on a button that opens nothing here. */}
                <Button variant="primary" className="hatch-topbar-new" aria-label="New issue" title="New issue (c)">
                  <svg className="hatch-topbar-new-glyph" viewBox="0 0 24 24" aria-hidden="true" focusable="false">
                    <rect x="11" y="4" width="2" height="16" rx="1" />
                    <rect x="4" y="11" width="16" height="2" rx="1" />
                  </svg>
                  New
                </Button>
                <Badge tone="primary">3 waiting</Badge>
              </>
            }
            menu={
              <>
                <Menu.Item href="/">Settings</Menu.Item>
                <Menu.Item href="/">Docs</Menu.Item>
              </>
            }
          />
          <div className="design-stage-page design-menu-stage">
            <h3>Board</h3>
            <p className="design-gallery-note">The page starts here.</p>
          </div>
        </div>
      </GallerySection>

      <GallerySection
        title="The marks"
        note="The Hatch egg, the Peck egg and the Assistant's shell, at the bar's size (24) and at 96, on the bar and on a light ground. On the bar the Hatch egg wears its own light blue to violet gradient (--hatch-mark-from to --hatch-mark-to), and falls back to the link's ink under forced colours. The Peck egg is Peck's orange (--peck-mark) ticked in Peck's ink (--on-peck-mark) on the bar, and likewise falls back to the link's ink, with the tick cut out, under forced colours. On the bar the Assistant's mark wears --assistant-yolk and --assistant-shell-1 to -3, and falls back to the link's ink under forced colours. On the page all three stay in currentColor, so each takes the ink of whatever it sits on. The Assistant's mark is round, three shell pieces round a spark, with no egg outline, so it is not taken for the Hatch egg."
      >
        {[
          { ground: 'bar', name: 'On the bar' },
          { ground: 'page', name: 'On the page' },
        ].map(({ ground, name }) => (
          <div key={ground} className={`design-marks design-marks--${ground}`} role="group" aria-label={name}>
            {[24, 96].map((size) => (
              <div key={size} className="design-marks-row">
                <figure className="design-marks-mark">
                  <HatchMark size={size} gradient={ground === 'bar' ? 'bar' : false} />
                  <figcaption>Hatch, {size}px</figcaption>
                </figure>
                <figure className="design-marks-mark">
                  <PeckMark size={size} paint={ground === 'bar' ? 'bar' : 'ink'} />
                  <figcaption>Peck, {size}px</figcaption>
                </figure>
                <figure className="design-marks-mark">
                  <AssistantMark size={size} paint={ground === 'bar' ? 'bar' : 'ink'} />
                  <figcaption>Assistant, {size}px</figcaption>
                </figure>
              </div>
            ))}
          </div>
        ))}
      </GallerySection>

      <GallerySection
        title="Width"
        note="`measure` caps the bar at --measure and centres it, the default the auth app leaves alone. `full` drops the cap and runs it to the box it sits in - the window, in a real app. This stage narrows --measure on itself, gallery furniture rather than a real width, so the two are visibly different without resizing the window."
      >
        <div className="design-stage design-stage--narrow-measure">
          <TopBar appName="Hatch" />
          <div className="design-stage-page">
            <p className="design-gallery-note">width=&quot;measure&quot;, the default: centred, capped.</p>
          </div>
        </div>
        <div className="design-stage design-stage--narrow-measure">
          <TopBar appName="Hatch" width="full" />
          <div className="design-stage-page">
            <p className="design-gallery-note">width=&quot;full&quot;: runs to the stage's own edges.</p>
          </div>
        </div>
      </GallerySection>

      <GallerySection
        title="Slots"
        note="An app adds to the bar rather than forking it: the leading slot sits after the logo, the trailing slot before the gear. The gear itself takes a menu slot, for whatever the app wants behind it beside Theme. The gear is always last, so it is in the same place in both apps."
      >
        <div className="design-stage">
          <TopBar
            appName="Hatch Docs"
            leading={<Badge tone="primary">Staging</Badge>}
            trailing={<Button>Sign out</Button>}
          />
        </div>
      </GallerySection>

      <GallerySection
        title="A narrow window, and a long name"
        note="The name is hidden at every width, and the logo link keeps it as its accessible name, so a long one costs the bar nothing. The logo and the gear keep their size: a target that shrank to make room for a title would be the wrong thing to shrink."
      >
        <div className="design-stage design-stage--narrow">
          <TopBar appName="Hatch Provisioning Console" />
        </div>
      </GallerySection>

      <GallerySection
        title="The gear, open"
        note="Pressing the gear opens Theme first, with the current choice checked, and the palette line beneath it: Random, the dice, Tune, the seed and its copy button. Turn Random on to roll a palette; paste a seed into the field to reproduce one. No menu passed, no divider and nothing below it."
      >
        <div className="design-stage design-stage--gear-open">
          <TopBar appName="Hatch Admin" menuDefaultOpen />
        </div>
      </GallerySection>

      <GallerySection
        title="The gear, with app items"
        note="A divider, then whatever the app passes as menu - here, two rows a real app's Settings and Docs would occupy."
      >
        <div className="design-stage design-stage--gear-open">
          <TopBar
            appName="Hatch"
            menuDefaultOpen
            menu={
              <>
                <Menu.Item as={NavLink} to="/design/color">Settings</Menu.Item>
                <Menu.Item href="/">Docs</Menu.Item>
              </>
            }
          />
        </div>
      </GallerySection>
    </GalleryPage>
  );
}
