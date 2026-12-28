# Design System Architecture

## Summary

Hatch's web apps share one vocabulary and one set of components, both living in
**`@hatch/ui`** — a package inside the `src/Hatch.Web` npm workspace, consumed
by both apps that render house chrome.

The design goal is a *property*, not a style guide.
The property is that **a color, radius, type step or spacing value written as a
literal in an app is a bug** — there is one place those values live, a designer
can change them there, and both apps change with them. Nothing enforces that
mechanically. What makes it hold is that the alternative is genuinely more work:
the token is already named, already has an answer in both themes, and is already
on a page you can look at.

Three things follow from it and are the rest of this document:

- **The vocabulary** — what is a token, what is not, and why the list is closed.
- **The day/night contract** — one stored choice, honoured by React apps and by
  pages that are not apps, resolved with no JavaScript in the common case.
- **The gallery** — Design, a page of the board (`apps/hatch/src/design`),
  where every token and component is rendered in both themes and in the
  states an app never shows you.

The mechanics of each consuming app live next to that app, in its own README.
What is here is the part no single app owns.

**What this document does not do is decide what Hatch looks like.** Every value
in `tokens.css` is a carried-across, considered starting point, not a final
answer. The four-step radius scale, the named type registers and the single
spacing base are the *philosophy*; the numbers in them are placeholders with a
home. A design pass moves the numbers, and the whole point of the structure
below is that moving them is an edit to one file rather than a rewrite of every
app.

## The workspace

`src/Hatch.Web` is a single npm workspace: `apps/*` and `packages/*`, one
hoisted `package-lock.json` at the root, one `node_modules`.

```
src/Hatch.Web/
  package.json          workspaces: ["apps/*", "packages/*"]
  package-lock.json     one lockfile, hoisted
  apps/
    hatch
  packages/
    ui                  @hatch/ui   — the vocabulary and the components
```

### Who consumes what

| App | `@hatch/ui` | Note |
|---|---|---|
| `hatch` | yes | Adopted the bar and the tokens; holds the gallery, Design, as a page |

Both apps use the same token names (`--bg`, `--card`, `--ink`, `--muted`,
`--line`, `--primary`…), so a future app can carry its own values under those
names and adopt `@hatch/ui` as a stylesheet swap rather than a rewrite.

## The vocabulary

[`packages/ui/src/tokens.css`](../src/Hatch.Web/packages/ui/src/tokens.css)
is the whole vocabulary. It states values and paints nothing.

### The rules

1. **A literal is a bug.** A color, radius, type step or spacing value written
   anywhere but `tokens.css` is a value a designer cannot find, cannot change,
   and that has no answer for the other theme.
2. **The list is closed.** A size outside the type table, a radius stated as a
   number, an eleventh spacing rung — each of those is a decision, and the way
   to make it is to add a token, not to write the number.
3. **No token may have its only definition inside a media query.** Every token
   is defined on bare `:root`; the dark palette *overrides*. A token that
   exists only under `prefers-color-scheme` is a token that vanishes in the
   other theme, and the failure is silent.
4. **Both themes are authored.** Dark is not light with the lightness flipped.
   Every value has a considered answer in both, and every review looks at both.
5. **The font is imported by the tokens**, not by an app entry point, so an app
   cannot adopt the vocabulary and forget the face it was drawn for.

### The registers

| Group | Tokens | The rule it carries |
|---|---|---|
| Font | `--ui`, `--mono` | Manrope Variable, self-hosted via `@fontsource-variable/manrope`. One request, ~25KB, `font-display: swap` |
| Radius | `--r` 8 · `--r-ctl` 6 · `--r-in` 4 · `--r-chip` 2 · `--r-pill` 999 | Card / control / nested block / chip. A circle is `50%`, which is a shape and not a scale step |
| Type | `--t-display` 32 · `--t-title` 28 · `--t-heading` 22 · `--t-subhead` 18 · `--t-section` 16 · `--t-meta` 15 · `--t-body` 14 · `--t-label` 12 · `--t-micro` 11, plus `--lh-tight` / `--lh-body` | Named registers, not sizes. `base.css` binds `h1`–`h6` to them, so a page states its rank with the right element and gets the right size |
| Spacing | `--sp-1` 4 → `--sp-10` 40, with `--sp-1-5` 6 and `--sp-2-5` 10 | Base 4. The two half-steps are named rather than hidden as literals so a design pass can see them and decide whether to keep them |
| Measure | `--measure` 1200px | Every page's content column is capped here |
| Ground | `--bg`, `--card`, `--ink`, `--muted`, `--line`, `--line-strong` | `--line-strong` is a line that has to carry weight: a pressed secondary button, a divider read against `--card` rather than `--bg` |
| Accents | `--primary`, `--danger`, `--success`, `--warn`, each with a `-bg` wash and a `-ink` | Four meanings, not four colors. `--warn` is amber rather than orange so it is not mistaken for `--danger` at a glance down a column |
| On-accent | `--on-accent`, `--on-accent-wash` | Ink laid *on* an accent fill. It flips with the theme: the dark accents are light blues and corals, and white on them is a ~2.2:1 label nobody can read |
| Chrome | `--chrome`, `--chrome-end`, `--on-chrome`, `--on-chrome-wash`, `--chrome-glow`, `--fill-from`, `--fill-to` | The bar's own ground: dark in dark mode, where the accents are light, so its ink is light in *both* themes. `--on-accent` stays the ink of an accent fill, including a tone chip that happens to sit on the bar. `--fill-from` and `--fill-to` carry the same hexes as `--chrome` and `--chrome-end`, for page elements painted as the bar is: a holiday look moves the bar and leaves them |
| Usage ramp | `--ramp-low`, `--ramp-mid`, `--ramp-high`, each with an `--on-ramp-*` ink | The budget battery and the usage bars: low/mid/high, the bands `apps/hatch/src/lib/utilization.ts` draws from. Authored per theme like the flow-viz tokens - dark lifts the red, since today's `--danger` is 2.8:1 on the dark `--card` |
| Series | `--series-1` … `--series-8`, plus `--on-series` | The categorical ramp, fixed order, CVD-validated. Not a ramp to improvise on. `--on-series` is the band label, fixed white on `:root` alone, like `--console*` |
| Letterbox | `--letterbox` | Black in both themes — it is the absence of picture, not a surface |
| Motion & elevation | `--transition`, `--shadow`, `--overlay` | Calm: nothing moves unless a person moved it |
| Scheme | `color-scheme` | Set alongside the palette in every guard. This is what keeps a native `<select>` popup from arriving white in a dark app |

### What is deliberately not a token

- **The fixed dimensions of an ornament.** A 40px avatar, a 64×48 album cover.
  They are sized to their content, and a designer retuning the spacing ladder
  must not resize them by accident. The ladder is for space *between* things.
- **Hairlines and 1–3px optical nudges.** Below the base, they are free.
- **A glyph scaled to fit a fixed box.** That is an ornament, not text, and the
  type table does not govern it.

## Day and night

### The contract

One stored choice — `auto | light | dark` — under one key, `hatch.theme`,
namespaced because both apps share an origin.

```
choice          <html data-theme>     what governs
--------------  --------------------  ------------------------------------
auto            (attribute absent)    prefers-color-scheme, in CSS
light           data-theme="light"    the bare :root palette
dark            data-theme="dark"     the [data-theme="dark"] palette
```

The dark palette is stated **twice, identically**: once under
`@media (prefers-color-scheme: dark)` guarded by `:root:not([data-theme='light'])`,
and once under `:root[data-theme='dark']`. That is what makes the toggle win in
*both* directions — an operator who prefers dark at the OS level and wants this
one app light gets it, and so does the reverse. The two blocks are the same
palette and have to be kept in sync.

`auto` **removes** the attribute rather than writing out the resolved value.
With no attribute, the media guard governs, so a machine that changes theme
while the tab is backgrounded is already correct on the next paint with no
JavaScript involved.

### The palette

A second stored value, under a second key: `hatch.palette`, the `hx1-…` seed
string the palette engine reads (`@hatch/ui/palette`). It is independent of the
choice — the choice says *which* of light and dark, the seed says *whose*
colours — and `hatch.theme` and `applyChoice` mean what they always did.

```
key                 holds                    absent, or unreadable
------------------  -----------------------  ---------------------------
hatch.theme         auto | light | dark      auto
hatch.palette       an hx1- seed             the house palette (tokens.css)
hatch.palette.last  an hx1- seed             no seed to return to
```

`hatch.palette` is the *applied* seed, so **Random is on exactly when it is
set** and every reader (the public site's `theme.ts` included) looks at that key
alone. `hatch.palette.last` is the seed most recently rolled, pasted or applied;
turning Random off removes the first and leaves the second, so turning it back on
returns the same theme. Both are written together by `storePalette` in
[`theme/randomPalette.ts`](../src/Hatch.Web/packages/ui/src/theme/randomPalette.ts),
which also holds `rollSeed` (the engine's `rollParams`, drawn from
`crypto.getRandomValues`, or `Math.random` without it) and `checkSeed` (the
engine's own refusal message, which is the inline text).

The configurator *previews* a seed and only Apply *sets* it: moving its controls
calls `previewPalette`, which writes the generated stylesheet and touches no
storage, while `setPalette` stores `hatch.palette` and `hatch.palette.last`, so
Random turns on; every other way out of the dialog reverts to the palette it
opened on.

A value that does not decode — malformed, or written by an older engine — reads
as absent, so a stale seed never half-applies.

`applyPalette(seed)` derives the palette from each of the token file's blocks
and writes **one generated stylesheet**: a `<style data-theme-palette>` appended
to `<head>`, after the `<link>` or `<style>` tokens.css arrives in, so it wins on
order alone. It restates the token file's three blocks with the derived colour
tokens and nothing else — the light `:root`, the dark palette under
`prefers-color-scheme` guarded by `:root:not([data-theme='light'])`, and
`:root[data-theme='dark']` — and both dark blocks take the same derived map,
so they are identical by construction. `applyPalette(null)` removes the element.
Auto therefore still flips with the OS in CSS, with no JavaScript.

**Why a stylesheet and not inline style on `<html>`.** An inline `style`
outranks every selector, so it could hold one value per token and no more: it
cannot be a light value and a dark one under the media guard or the attribute.
It would pin the palette to whichever theme was resolved when it was written,
and break the property above — Auto following the OS with no JavaScript.

**The status bar.** `applyThemeColor` writes the derived `--chrome` when a
palette is on, so the browser's bar matches the page's bar. Auto with a palette
is the one case that now writes the `theme-color` override (for the OS
preference) rather than removing it, because the OS-keyed pair in `index.html`
is the house chrome; `ThemeProvider` re-applies when `resolved` changes so that
override follows an OS flip.

**Random in the gear.** `<ThemeSwitch>` carries the control: a `Random` switch,
a dice (disabled while Random is off), the seed in a monospace field, and a copy
button with a `role="status"` region that says "Seed copied". Committing a seed
(Enter or blur) applies it and turns Random on; a refused one gets an inline
`role="alert"` and changes nothing. `standalone/topbar.ts` builds the same line
in DOM calls with the class names the component declares
(`standaloneClasses.test.ts` holds it to that) and the glyphs from
[`components/themePickerIcons.ts`](../src/Hatch.Web/packages/ui/src/components/themePickerIcons.ts),
and drives the store through `storePalette` and `applyPalette`. Tune, after the dice,
opens `<PaletteConfigurator>`; the standalone bar draws no Tune, since it would bring React and the Modal onto a page that is not a Vite app.

**Holidays in the gear.** One line after the palette's: a `Holidays` switch, a note
at the line's far end, and **Take it off** while a look is being tried. Every word
comes from `holidayLine()` in `theme/holiday/store.ts`, so `<HolidaysLine>` and the
standalone bar's `holidaysLine()` draw the same thing; a press goes through
`setHolidaysOn` or `endTrying`, and `watchHolidayLine` redraws every bar on the page.
The line is `contain: inline-size`, so a long note wraps instead of widening the panel.

Everything that reads the palette is told when it changes: `useTheme()` carries
`palette`, `lastSeed` and `setPalette` beside `choice`, and the consumers that read computed
colours (the Monaco editors, mermaid, the gallery's token values) depend on
`palette` as well as `resolved`.

### The mechanism, and why it is in two files

[`theme/themeStore.ts`](../src/Hatch.Web/packages/ui/src/theme/themeStore.ts) is
the whole mechanism — read, write, resolve, apply, watch — with **no React in
it**. [`theme/ThemeProvider.tsx`](../src/Hatch.Web/packages/ui/src/theme/ThemeProvider.tsx)
is only the React around it: the state components read, the subscription, the
context.

The split exists because there are three callers. The others are
[`standalone/topbar.ts`](../src/Hatch.Web/packages/ui/src/standalone/topbar.ts),
the bar on pages Hatch did not build with Vite, and
[`apps/site/src/theme.ts`](../src/Hatch.Web/apps/site/src/theme.ts), which runs
`applyPalette(readPalette())` and `applyChoice(readChoice())` on the public site and has no control. Those pages must read and write
the *same* stored choice as the apps — a house where the theme you picked in
one app does not survive the click into Swagger is a house with two themes —
and importing `ThemeProvider` to get it would drag React onto a static page to
run twelve lines of `localStorage`.

Three behaviours worth knowing before touching it:

- **`localStorage` throws** rather than returning null in a partitioned or
  locked-down context. An unreadable store means `auto`; an unwritable one means
  the choice holds for the tab and is forgotten on reload. Neither is an error
  worth surfacing — refusing to change theme at all is worse.
- **The attribute and the palette are written in one `useLayoutEffect`**, not
  `useEffect`, so a stored `dark` on a light-preference machine never shows a
  light frame first, and a stored seed never shows the house palette first.
- **`useTheme()` throws outside a `<ThemeProvider>`.** A silently-light toggle
  is harder to find than a stack trace, and `<TopBar>` always renders the switch
  — so a provider above it is a requirement, not a nicety.

## The phone

One breakpoint, `40rem`, governs layout everywhere it changes:
[`apps/hatch/src/lib/viewport.ts`](../src/Hatch.Web/apps/hatch/src/lib/viewport.ts)
exports it as `PHONE_QUERY`, and both apps' CSS writes the same value in the
same words, as a bare `@media (max-width: 40rem)`.

It is seen, not merely read, at the `iPhone 14 Pro` profile
[docs/browser-testing.md](browser-testing.md) renders — never on a hand-held
device.

That is a literal, and "The rules" §1 above says a literal is a bug — but a
media query cannot read a custom property, so a breakpoint has nowhere else to
live. It is the one width value the vocabulary's closed list does not reach:
that rule governs color, radius, type and spacing values painted on the page,
not the query that decides which rules apply. `viewport.ts` and the CSS are
the two places it is written, and they are kept identical by hand, the same
way the dark palette above is kept in sync by hand across its two blocks.

Layout follows width — this breakpoint. Touch behaviour follows a different
axis, `(pointer: coarse)`, already read in
[`MarkdownEditor.tsx`](../src/Hatch.Web/packages/ui/src/components/MarkdownEditor.tsx).
The two are deliberately not conflated: an iPad has a coarse pointer and a
desk-width screen, and either query trying to do both jobs would misclassify
it.

Display mode is a third axis, beside width (`PHONE_QUERY`) and pointer
(`(pointer: coarse)`): read from `(display-mode: standalone)` - plus the
iOS-only `navigator.standalone` flag, since Safari never implements the media
query - via `useStandalone()`, also in `viewport.ts`. It governs one thing:
whether a second document may ever be asked for at all, which is what gates
`IssuePeek`'s "New tab" button and the confirmation chicklet's key link before
either opens a `target="_blank"` anchor instead of a routed `<Link>`. Nothing
else keys off it today.

Below `40rem`, the document itself is the scroller — not a fixed-height shell
with a nested element scrolling inside it. That is what lets an on-screen
keyboard resize the visual viewport without leaving a nested scroller stranded,
and it is what lets a mobile browser's chrome collapse on scroll at all. The
board page is the one exception, and only installed (standalone): there is no
browser chrome to collapse and no on-screen-keyboard editor on that page, the
two reasons the document scroller was chosen, so it pins the shell back to
`100dvh` (`.hatch-board-page--pinned`) and its columns scroll inside it.

The top bar is stuck while the document scrolls: `position: sticky` at the top
of `.hatch-app`, in a phone block of
[`App.css`](../src/Hatch.Web/apps/hatch/src/App.css), and not a shell pinned to
the screen's height on every page. A pinned shell would take the document away
as the scroller, which is the thing the paragraph above chose it for: the
issue page's editor would sit under the keyboard, and a browser's own bar
would stop folding away. The rule is that app's own and reaches only its direct
child bar, so `TopBar.css`, which the auth app and Peck share, does not change.
The pinned board is the exception, left alone by a `:not(:has())` test, as its
bar is already fixed above the scrolling columns. Whatever else sticks takes
the bar's `48px` as its offset (a stacked column head, the remand cloud), the
root's `scroll-padding-top` keeps a link to a place in a page and focus
scrolling below it, and a panel opened from the bar is capped to the room
under it. `48px` is written out because `--topbar-h` is scoped to the bar and a
sibling cannot read it.

A dialog's sheet follows the visual viewport while the keyboard is up: `dvh`
does not shrink for a keyboard, so `Modal` reads `visualViewport` and sets
`--hatch-modal-top`, `--hatch-modal-bottom` and `--hatch-modal-height` on its
overlay (`modalViewport.ts`), and the phone block of `Modal.css` reads them.

## Adopting `@hatch/ui`

### The wiring

An app's own stylesheet takes the vocabulary and the document layer:

```css
/* apps/<app>/src/theme.css */
@import '@hatch/ui/tokens.css';
@import '@hatch/ui/base.css';
```

and the entry point provides the theme and the bar:

```tsx
/* apps/<app>/src/main.tsx */
import { ThemeProvider } from '@hatch/ui';
import './theme.css';

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <ErrorBoundary>
      <ThemeProvider>
        <BrowserRouter basename="/apps/<app>">
          <App />
        </BrowserRouter>
      </ThemeProvider>
    </ErrorBoundary>
  </StrictMode>,
);
```

```tsx
/* apps/<app>/src/App.tsx */
import { TopBar } from '@hatch/ui';
<TopBar appName="Hatch <App>" />
```

Add `"@hatch/ui": "*"` to the app's `dependencies` — a workspace link, so
editing a token hot-reloads with no publish step — and add
`../Hatch.Web/packages/*/src/**/*.*;../Hatch.Web/packages/*/package.json` to the
app's MSBuild `Inputs` glob. Without that last line a token edit will not
retrigger the app's incremental build, and the app will ship a stale palette
from a build that looked successful.

### Two entry points, because they are two kinds of thing

`tokens.css` states values and paints nothing. `base.css` paints: the box model,
the body's face and ground, the heading scale bound to the type registers, the
native form controls, and one utility, `.hatch-visually-hidden`: a name that
must be in the outline but not on the screen.

The native controls are why `base.css` exists at all rather than being a
convenience. `<Field>` renders a label around a control the *app* supplies — a
raw `<input>`, `<select>`, `<textarea>`. If those rules lived only in one
consuming app's own stylesheet, a `<Field>` specimen in the gallery would
render a naked browser input, and a gallery that shows a component looking
different from how it looks in the app is worse than no gallery.

The controls it dresses are an enumerated list: text, email, number, password,
datetime-local, search, date and time, an `<input>` with no `type` at all, and
`select` and `textarea`. The list is enumerated rather than "every input but
checkbox" so that a type the house has not considered arrives looking wrong and
gets a decision. These controls share `--r-ctl` and a one-step-darker border on
hover with buttons, and pad one pixel short of a button on the block axis so the
two are the same height on a row.

On a coarse pointer the same list is restated at `--t-section` (16px) instead
of `--t-body` (14px): iOS Safari zooms the page on focusing any control under
16px, which is the jiggle a phone user does to get the page back after
editing. Above 16px buys nothing, so the desk keeps `--t-body`.

Two rules are deliberately **not** in `base.css`, and each app states its own:

- **`p { margin: 0 }`.** An app laid out against the browser's default
  paragraph margins, with its own utilities stacked on top, and the gallery
  making the opposite call, are both legitimate choices. Zeroing it centrally
  would move text on every page of the first kind of app.
- **`html, body, #root { height: 100% }`.** A full-height flex shell is an
  app-shell decision, not a property of the vocabulary.

### The components

| | |
|---|---|
| Chrome | `<TopBar>`, `<ThemeSwitch>` |
| Frame | `<PageHeader>`, `<Card>`, `<Grid>`, `<Table>`, `<Modal>` |
| Controls | `<Field>`, `<Button>` |
| Text | `<Badge>`, `<Text>` |
| Identity | `<ProjectMark>` |
| Palette | `<PaletteBoard>` |
| Configurator | `<PaletteConfigurator>`, built from `<ParameterControls>` (with `<HueDial>` and `<ParameterSlider>`), `<PaletteBoard>` and `<Modal tone="console">` |
| The exception | `<EmptyState>` |

The ten primitives after the chrome are extracted from CSS conventions that
already existed and repeated across the house's apps, rather than invented -
`<ProjectMark>` is the one exception to "extracted rather than invented": a
project never had a mark before HA-216, so this one was designed, not lifted.
That is why the rest of the set is small and why it is the right small set.

`<ProjectMark>` draws a project's own uploaded logo if it has one, else an
icon from a curated, closed stock set vendored into `packages/ui/src/icons`
(licence text beside the glyphs), else the letters of its key on a ground of
its own colour. The colour arithmetic — is this a valid colour, and which ink
reads on it — is `@hatch/ui`'s `color.ts`: it used to live only in
`apps/hatch/src/lib/color.ts` for status columns, and moved here so a
project's mark and a status pill compute their ink the same way; `apps/hatch`
keeps just the status-specific default and `statusVars`.

Four conventions run through them:

- **Polymorphic where the tone belongs on an existing element.** `<Text as="td">`
  colors a cell rather than wrapping its contents in a span with an opinion.
  `<Button as={Link}>` navigates, and middle-click and open-in-new-tab come from
  the element rather than from the paint.
- **Variant names say what the phrase *means*, not how loud it is** — `muted`,
  `danger`, `success` — and the resting variant is the default because it is the
  default in practice.
- **Renders-nothing discipline.** A component with nothing to say renders
  nothing: no empty table with a "no rows" row, no reserved slot for an absent
  description. `<EmptyState>` is the named exception, and the fact that you have
  to import it is the point — an empty state you import is an empty state
  somebody decided on.
- **A component restates its own appearance** rather than leaning on `base.css`,
  so it renders correctly in an app that took the tokens and not the document
  layer.

`<TopBar>` deserves its own note. It is 48px — one row, the height of the
control in it — replacing about 131px of gradient header, and it is **not a page
heading**: the app name is a wordmark in a `<span>`, so the `<h1>` stays with the
page's own heading, which is what `<PageHeader>` owns. An app that needs more in
the bar passes `leading`/`trailing`. Nothing app-specific compiles into it, and
extending it by forking it is the failure this package exists to prevent. Its
left corner is the Hatch mark and the app name, one link to the app's own home
(`homeHref`). The mark is `<HatchMark>`, an inline SVG in `currentColor` drawn
from `packages/ui/src/brand/hatchMark.ts` rather than an image served from a
public path, because the package must not know where an app is mounted, and
because the mark then takes the bar's own ink in both themes with no second
file. That one file is the geometry's only source: `npm run icons` in
`apps/hatch` generates `hatch-logo.svg` at the repository root, the favicons
and the PWA icon set from it, and `brandAssets.test.ts` refuses a drift
between them. The bar is painted from the chrome tokens, not from
`--primary`: its own ground diverges from the accent fill the buttons use.
`<HatchMark>` also takes a `gradient` prop, off by default, that paints the
egg from `--primary` to `--fill-to` instead of `currentColor` - the one
coloured egg licensed inside an app document, the auth app's sign-in page, and
one a holiday look does not dress.
The favicons and icon set stay literal, since they are SVG files fetched
outside any document, where no token is in scope.

`width` picks how far it runs: `measure` caps it at `--measure` and centres it,
which the auth app leaves at its default. The hatch app passes `full`,
because the board under it runs edge to edge too — a bar narrower than the
board it introduces would misalign every column against it — and carries its
primary nav in `leading` and the battery-and-attention cluster in `trailing`.
Below `40rem` the hatch app changes what those slots hold rather than
`<TopBar>`'s own markup: `leading` goes empty (the primary nav's pages move
into the gear's panel instead, flattened with their group labels), and
`trailing` keeps the same battery-and-attention cluster it carries on the
desk, beside the gear - the attention control alone narrows, to make room in
a row that no longer has the desk's width to spend.

`<Modal>` has one slot worth naming. Its panel caps at the viewport and scrolls,
which is right until the dialog holds a row that has to stay reachable — its
actions. Passing `footer` moves that row out of the scroll: the panel becomes a
frame, the body takes the slack and scrolls inside it, and the foot is pinned
under both. Reach for it when the content has no ceiling — a list as long as
the subtree, a description as long as the brief — and leave it off otherwise,
because a dialog of four fields is better as one block than as three. It is a
modifier and not a new default for the same reason: the dialogs that pass no
footer are laid out against the panel being the scroller, and they stay that
way.

Below `40rem` the panel is a sheet rather than a keyhole: full width, flush to
the bottom, rising with only a small top inset, capped at `100dvh` less that
same inset and scrolling inside. `footer` still pins the foot exactly as it
does at desk width. While a sheet is open the page behind it does not scroll —
`body:has(.hatch-modal__overlay)` inside the same media query, pure CSS and no
`Modal.tsx` effect, because `Modal` is not portalled and `:has()` stays correct
when a dialog stacks over another rather than needing a mount/unmount count.

`<Table>` always renders its scroll wrapper, whether or not `scroll` is passed.
Above `40rem` an unwrapped table without `scroll` looks exactly as it always
has — the wrapper carries no `overflow` rule of its own there. `scroll` opts a
table into a sideways-scrolling box at any width, for the table that is wider
than the page; below `40rem` every table scrolls that way automatically,
`scroll` or not, because a table is the one thing on a page that genuinely
cannot reflow to a phone's width.

### Pages that are not React apps

`@hatch/ui/standalone/topbar` is `<TopBar>` built with DOM calls instead of
React, for a page that cannot import the React component. Swagger UI
(Swashbuckle's own document, reached only through injected `<head>` content)
is the one in the house, and it takes the bar. `apps/chrome` is the build: a
workspace whose whole source is `import '@hatch/ui/standalone/topbar'`, emitted
by Vite into `wwwroot/apps/chrome/` as an IIFE `topbar.js`, one `topbar.css`
(the token file plus the bar's own stylesheets) and the Manrope faces under
`assets/`. The `BuildChrome` target in `Hatch.Api.csproj` runs it with
`BuildAuth`. The names are fixed, not hashed, because `Program.cs` spells them
into the `UseSwaggerUI` call; the `/apps` static mount serves them same-origin.

`UseSwaggerUI` injects three things, in this order:

```html
<link rel="stylesheet" href="/apps/chrome/topbar.css">
<link rel="stylesheet" href="/apps/chrome/swagger.css">
<script>window.hatchTopBar = { appName: "Hatch API", theme: "switch" };</script>
<script src="/apps/chrome/topbar.js"></script>
```

The token file goes first because `swagger.css` (`apps/chrome/public/swagger.css`,
copied verbatim) restates no colour: every value in it is a `var(--…)` from
`tokens.css`, which already carries both themes and both guards. So the sheet
needs no dark rules of its own and no palette logic. At evaluation the bar
runs the same sequence an app does — `applySharedSeed`, then
`applyPalette(readPalette())`, then `applyChoice` — and the Random palette's
`<style data-theme-palette>` overrides those same tokens, so a stored
`hatch.palette` (or a `?palette=<seed>` on arrival, which is stripped from the
address) repaints Swagger in light and dark. The method colours and Swagger's
own typeface are left as Swagger draws them. The config rides a global because
Swashbuckle's `InjectJavascript` writes a `src` and nothing else.

`theme` is `switch` (the page is themed — render the Auto/Light/Dark control) or
`light`/`dark` (the page has one appearance — pin the root to it and render no
control).

What is shared is the stylesheets — the *same* `TopBar.css` and
`ThemeSwitch.css` files the React components import — and the theme store.
What is restated is about twenty elements of markup. **The rule that keeps the
two in step: the standalone file may not invent a class name.** Every class in
it appears in one of the two React components. A change to the CSS reaches
both; a change to the *markup* has to be made twice, and that is the price of
not shipping React to a static page.

`base.css` is deliberately not imported there. It paints the body, and a host
page like this has its own design; the bar dresses itself and touches nothing
outside its own `<header>`.

## The gallery

**Design**, under Manage, is every token and component rendered in both
themes and in the states an app never shows you. It is a page of the board
(`apps/hatch/src/design`, [docs/the-design-gallery.md](the-design-gallery.md))
rather than an app of its own - HA-2250 folded what used to be `apps/design`
into it, so that the gallery, like every other page, wears the board's own
bar and falls through to the board's own error boundary.

It is a workbench, not a product surface. Its purpose is that a component built
after it exists is developed *there* — against its own disabled, loading, error,
empty and long-content states — rather than inside a page of a consuming app
where only the happy path is visible.

### Adding a section

One entry in [`sections.ts`](../src/Hatch.Web/apps/hatch/src/design/sections.ts):

```ts
{ group: 'Components', slug: 'toolbar', title: 'Toolbar', Page: ToolbarPage },
```

That puts it on the rail, on a route and behind a deep link at
`/design/toolbar`. **Nothing else enumerates the sections** — the rail's
groups are derived from the entries in first-appearance order, and `/design`
and any unknown slug redirect to the first one. A group appears when it has
something in it, rather than sitting empty on the rail as a promise the
gallery cannot keep.

Within `Components` the order is the order a page is built — the chrome, then
the frame, then what goes in it, then what it says — rather than alphabetical,
so a designer reading the rail top to bottom reads it in the order the
decisions compound.

A page is built from the helpers in
[`components/Gallery.tsx`](../src/Hatch.Web/apps/hatch/src/design/components/Gallery.tsx):
`<GalleryPage>` (title, one line saying what the group is for, the specimens,
rendered through `@hatch/ui`'s own `<PageHeader>`), `<GallerySection>` (a named
run, whose `note` carries **the rule the run exists to state** — the rule is
the part a designer needs and the swatch is only the evidence),
`<TokenName>`/`<TokenValue>`, and `<PhoneFrame>` for a specimen shown at phone
width — an iframe onto the gallery's own `/design/<slug>` address, which draws
nothing while itself framed, so the frame cannot nest inside itself.

### Three rules the gallery is held to

- **It reads the values the browser resolved** rather than restating them, so a
  swatch can never disagree with the token it claims to show. That is
  [`lib/useTokenValues.ts`](../src/Hatch.Web/apps/hatch/src/design/lib/useTokenValues.ts).
- **It holds no component CSS of its own.** It shows a component by rendering
  it, never by restating its styles. The only rules under the "Design gallery"
  banner in `apps/hatch/src/App.css` are the gallery's own chrome and the
  frames its specimens sit in, every one `design-`-prefixed so a gallery rule
  can never reach a board page by accident. A gallery whose copy of a
  component's CSS can drift from the component is a gallery that lies.
- **The specimens are live.** The buttons press, the fields take typing, the
  modals take over the page and give focus back. A specimen that mocks its own
  behaviour is a specimen that can be wrong about it.

## The plumbing tax: a new app, in several places

A new app under `apps/` costs edits outside its own folder, each paid once
already by `apps/auth` — the only other app to join `apps/hatch` so far — so
this is a checklist rather than an estimate.

1. **`src/Hatch.Api/Hatch.Api.csproj`** — an `<AppName>Source` `ItemGroup` and a
   `Build<AppName>` target `BeforeTargets="Build" DependsOnTargets="NpmInstall"`,
   guarded by `Condition="'$(Skip<AppName>Build)' != 'true'"`, running
   `npm run build -w apps/<app>` from `../Hatch.Web`. `NpmInstall` is the only
   target that shells out to `npm install`, and it does it once at the workspace
   root. **The `Inputs` glob stays per-app** — that is what keeps an edit to one
   app from rebuilding the other — so an app consuming a shared package must
   include `../Hatch.Web/packages/*/src/**/*.*` in its own glob. Spelled
   `packages/*/src` rather than `packages/**` so a stray `node_modules` under a
   package can never widen it.
2. **`src/Hatch.Api/Dockerfile.api`** — a `COPY` of the app's `package.json` into
   the `web-build` stage *ahead of* `npm ci`, and `-p:Skip<AppName>Build=true` on
   the `dotnet publish` line. The first is not optional: `npm ci` reads the
   lockfile, finds a `link:` entry for every workspace, and fails outright if
   that manifest is not on disk.
3. **`src/Hatch.Api/Program.cs`** — `AddRedirect("^apps/<app>$", "apps/<app>/")`
   and `MapFallbackToFile("/apps/<app>/{*path:nonfile}", …)` for an app with a
   client-side router.
4. **`.github/workflows/ci.yml`** — the `app:` matrix.
5. **`Makefile`** — add the app to `WEB_APPS`, the list `test-web` runs.
   `make test-web WEB_APP=<app>` runs one of them. The apps run one at a time
   rather than with `--workspaces` so the `==>` line says which one is
   building when something fails.

Inside the app's own folder: `package.json` (name, the standard
`dev`/`build`/`lint`/`preview` scripts, `"@hatch/ui": "*"`), and a
`vite.config.ts` with `base: '/apps/<app>/'`, `outDir` pointing at
`src/Hatch.Api/wwwroot/apps/<app>`, `emptyOutDir: true`, and the
`hatchRevision({ app: '<app>' })` plugin.

One trap, because it has cost time before: **`.gitignore`'s NuGet
`**/[Pp]ackages/*` rule is a path glob, not a NuGet-aware one**, and it
silently swallowed `src/Hatch.Web/packages/` — `git add` reported nothing and
`git status` stayed clean. It is negated explicitly now, but anything new under
a directory called `packages` wants a `git check-ignore` before it is trusted.

Build with `make` (`make build`, `make test-web`) rather than a bare `dotnet`:
the npm step needs the shell profile.

## Tripwires

The properties above stop holding if any of these is done:

- **A literal color, radius, type size or spacing value in an app's CSS.** The
  first one is free and invisible; the tenth is a design pass that has to grep.
  For colour, `apps/hatch/src/lib/literalColours.test.ts` is that grep, made
  permanent: it walks every `.css`/`.ts`/`.tsx` file under `apps` and
  `packages` (test files and `tokens.css` itself excepted) and fails
  `make test-web`, naming the file and line, on a literal hex, `rgb()` or
  `hsl()` colour. Its allowlist - the handful of literals that are meant to be
  there, such as an SVG generated outside any document - sits at the top of
  that file, each entry a reason.
- **A token defined only inside a media query.** It vanishes in the other theme
  and nothing says so.
- **The two dark blocks in `tokens.css` drifting apart.** They are the same
  palette written twice; an edit to one is an edit to both.
  `apps/hatch/src/lib/tokens.test.ts` fails `make test-web` when they do, and
  names the token that drifted - and fails the same way when a token in the
  dark blocks has no definition on the light `:root`.
- **A class name invented in `standalone/topbar.ts`.** The bar's two builds stay
  in step because the CSS has one source and the standalone file only *uses*
  what the components declare.
- **Component CSS copied into the gallery.** A gallery that restates a component
  can be wrong about it, and it will be wrong exactly when it matters.
- **An app consuming `@hatch/ui` without `packages/*/src` in its MSBuild
  `Inputs`.** The build stays green and ships a stale palette.
- **React imported into `theme/themeStore.ts`.** That puts React on Swagger UI.
- **Extending `<TopBar>` by forking it.** It takes `leading` and `trailing` for
  exactly this reason.

## See also

- [`docs/ethos.md`](ethos.md) — the rule that constrains every commit, and which
  applies to gallery sample content as hard as to the apps: a `<Card>` example
  says "Living Room", never a real room in a real house, and never a real domain.
- [`docs/the-design-gallery.md`](the-design-gallery.md) — the gallery, from
  the board's own docs.
- [`docs/runners-page-design.md`](runners-page-design.md) — the spec the Runners
  page is built to.
