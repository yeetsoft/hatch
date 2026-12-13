# Runners Page Design

## Summary

The Runners page is the master-detail replacement for the Runners and API keys
pages — **a runner is a key, with its sessions beneath it** (epic HA-1934). The
list of runners is on the left, the selected runner's sessions and settings are
on the right. It serves three people: **admins** who create and revoke runners,
**owners** who steer the runners they control and make and revoke their own, and
**viewers** who watch.

It is built from **`@hatch/ui` components and `tokens.css` tokens only**. A
colour, radius, size or space value written as a literal for this page is a bug,
for the reason [Design System Architecture](design-system-architecture.md)
gives; the token is already named and already has an answer in both themes.

The sections, in order:

- **Routes and layout** — the nested routes, the desk's two panes, the phone's
  two pages.
- **Who sees what** — the three variants, the one rule that picks between them,
  and the wall-off case.
- **Empty states** — what each "nothing" says, and which words it uses.
- **The list** — the glyph and its ranking, the row's three lines, the sort,
  and where Create runner sits.
- **The detail** — the five sections, grouped by who writes each field, what
  each saves, and where its refusal lands.
- **Creating, rotating and revoking** — the create modal, the one-time secret
  panel, and the two confirmations.
- **Components** — what the page reuses, changes, moves, adds and removes, by
  name.
- **Building it** — the order HA-1942 follows, the tests, and the renders that
  close it.

## Routes and layout

**The routes are nested in `App.tsx`**: `<Route path="/runners"
element={<RunnersLayout/>}>` with an `index` child and a `:name` child. The
layout owns the list — one `useRunners` poll, `POLL_MS` unchanged at 20 s, asking
`?ended=false` so each runner carries its live sessions alone — a second poll
at the same interval for the picked runner (`useRunner`, which reads
`GET /api/runners/{name}`), and the one-time secret state, and renders `<Outlet/>` as the detail. The secret
lives in the layout so it survives moving between runners. `/api-keys` and its
nav row are removed, with no redirect. `AttentionPanel`'s link to `/runners`
stays; the board's robot head links to `/runners/:name`.

**`:name` is `encodeURIComponent(name)`.** The detail finds its runner in
the list's data, so revoked runners, which stay in the list, resolve, and the
`No runner called` rule is the list's; the picked runner is then read on its own
for its sessions, ended ones included, since the list leaves them out. A press
on the detail refreshes both reads together. Until that read lands the detail
draws the list's live sessions and no Recent sessions card. An unknown name draws `<EmptyState message="No runner called Quill.">`
(the name as typed) with `<Button as={Link} to="/runners">` back to the list.

### Desk

Wider than `PHONE_QUERY` (`40rem`, see "The phone" in
[Design System Architecture](design-system-architecture.md#the-phone)), the
layout draws `.hatch-page` with a modifier, `.hatch-page--split`. The modifier
exists because `.hatch-page` is itself the desk scroller, and `.hatch-page > *`
caps every child at `--measure` with `flex: none`. A grid inside it therefore
needs the modifier to lift the cap (`max-width: none`), stop the page scrolling
(`overflow-y: hidden`) and let the grid fill the rest (`flex: 1; min-height: 0`).

- **The grid is `grid-template-columns: 1fr 2fr`** — ratios, no pixel widths —
  with a gap of `--sp-5`.
- **Each pane is `overflow-y: auto; min-height: 0`**, so the list scrolls on its
  own and the detail on its own.
- **The page `<h1>` "Runners" is `PageHeader`** above the grid; the detail's
  `PageHeader` is `level={2}`.
- **The `index` route's right pane is** `<EmptyState message="Pick a runner to
  see its sessions and settings.">`.
- **The selected row has `aria-current="page"`** and a `--primary-bg` ground.

### Phone

`usePhone()` from
[`lib/viewport.ts`](../src/Hatch.Web/apps/hatch/src/lib/viewport.ts) picks two
pages in place of the grid.

- **`/runners` draws** the h1 `PageHeader` "Runners" and the list.
- **`/runners/:name` draws no layout heading.** The detail is headed by
  `<Button as={Link} to="/runners">` reading "Runners" with a back chevron — a
  text glyph `‹` in `<span aria-hidden="true">`, as `OmniBar` does its `❯`,
  since `@hatch/ui` has no icon set to import. The detail's `PageHeader` is
  `level={1}`, so there is never more than one h1.
- **The document scrolls** (`.hatch-page` is `overflow-y: visible` below
  `40rem`), and nothing is sticky.
- **Session controls wrap** (`hatch-reorder--wrap`); `Table` scrolls by itself
  below `40rem`.

## Who sees what

Three variants, picked by one rule, stated once:
`isAdmin ? admin : runner.canControl ? owner : viewer`.

| Variant | Who | Sees |
| --- | --- | --- |
| Admin | `useMe().isAdmin` | Everything: Create runner, owner select, rotate, revoke. |
| Owner | `runner.canControl`, not admin | Edits tags, `under` and bounds; pause, resume, stop, orders, pause all, stop all. Creates a runner of their own, and rotates or revokes one that is theirs (`runner.yours`); no owner select. |
| Viewer | `runner.canControl` false | Everything read-only. |

- **Admin** sees every control on the page, and is the only variant that picks
  an owner: on Create runner, and on any runner's Identity card. An admin rotates
  or revokes any runner. The Owner field on
  Create runner carries a hint, and the Identity card carries the same sentence
  under the owner select: the key reads through its owner's scope, so it sees only
  the projects its owner sees, and `nobody` means it sees every project. The text
  is `OWNER_SCOPE_HINT` in
  [`runnerKey.ts`](../src/Hatch.Web/apps/hatch/src/lib/runnerKey.ts).
- **Owner** (a signed-in `user`) sees **Create runner**, and the dialog has no
  Owner field: it says "The runner will be yours." with the same scope hint, and
  sends no owner, so the server makes the caller the owner. On a runner that is
  theirs (`runner.yours`) the Identity card has **Rotate key** and **Revoke**,
  and reads the owner as text, with no owner select. On a runner that is not
  theirs, or one with no owner, neither button is drawn. The rule is
  `canCreateRunner` and `canManageKey` in
  [`runnerKey.ts`](../src/Hatch.Web/apps/hatch/src/lib/runnerKey.ts).
- **Viewer** sees values drawn as `Text`, never as disabled inputs, which read
  as bugs. Where controls would be, one line at the top of Live sessions says
  `{runner.for ?? 'its owner'}'s to control` — the existing phrase from
  [`RunnersPage.tsx`](../src/Hatch.Web/apps/hatch/src/pages/RunnersPage.tsx), in
  `Text tone="muted"`.
- **Wall off** means `useMe().me.kind` is `local` or `none` (role null), so
  nobody is admin and `canControl` is true: it draws the owner variant. Create,
  rotate, revoke and owner select do not appear, even where `runner.yours` is
  true, because those routes are dormant there and `hatch config` bootstraps the
  runner. This is also the
  signal the empty states below read.
- **A revoked runner has no actions for anyone**, and its config draws as
  read-only values.
- **A `once` session draws no controls**, only `Text tone="muted"` "one
  increment", as `RunnersPage.tsx` does today.

## Empty states

All are `EmptyState` unless noted. Loading, failed and empty are three kinds of
"nothing", and each keeps its own word.

- **List, no runners, admin** — "No runners yet. A runner is a key: create one,
  then hand its secret to a checkout." with Create runner as the `action`.
- **List, no runners, user** — the same words and the same Create runner
  action as the admin's.
- **List, no runners, wall off** — "No runners yet. Run `hatch config` in a
  checkout and it makes its own."
- **Loading** (`runners === null`) draws nothing.
- **A failed read** is the existing `<p className="text-danger">` line above the
  stale list, never an `EmptyState`.
- **Detail, no live sessions** — "No live sessions. Start one with `hatch
  go-to-work` in a checkout set up with this key.", drawn muted.
- **Detail, no recent sessions** — that section is omitted, by the
  renders-nothing discipline.

## The list

The list is the master pane on the desk and the whole page on the phone. It
reads each runner's sessions from the list's own data — `runner.sessions`, the
live sessions and the last 20 of history (HA-1936, HA-1937) — and draws one row
per runner. The field is named here and its shape is not restated.

### The glyph

**`RunnerGlyph` is a new app component** in `apps/hatch/src/components`, not a
`Badge`. `Badge` has no warn tone and none is added.

- **One runner, one glyph.** The states rank gone > out of usage > throttled >
  paused > working > idle, and the runner shows the highest-ranked state among
  its *live* sessions.
- **A session is live** when it is not ended and `now - lastSeenAt <=
  goneAfterSeconds`. `goneAfterSeconds` stays on the runner, as today.
- **A session's own state is today's `runnerActivity`** in
  [`lib/runners.ts`](../src/Hatch.Web/apps/hatch/src/lib/runners.ts), applied
  to that session instead of to the runner.
- **`stopping` shares paused's rank and glyph**, with the word "Stopping".
- **No live session, but heard from at some point** — the runner's own
  `lastSeenAt` is not null, which the server takes over every session it has had,
  ended ones included — is `gone`. The list read carries live sessions alone, so
  the rule reads that field and never the runner's `sessions`.
- **Never heard from (`lastSeenAt` null) is `none`**: the words are "Not
  started", it ranks below idle, and it never reads as `gone`. A runner that has not started is not a
  runner that went missing.

| State | Shape | Token | Light / dark |
| --- | --- | --- | --- |
| gone | ring, diagonal slash | `--danger` | #d32f2f / #ff6b6b |
| out of usage | solid disc, bar cut out | `--danger` | same |
| throttled | half-filled disc | `--warn` | #b26a00 / #ffb74d |
| paused, stopping | two vertical bars | `--primary` | #0066cc / #66b3ff |
| working | solid disc | `--success` | #388e3c / #66bb6a |
| idle | hollow ring | `--muted` | #666666 / #999999 |
| none | dashed ring | `--muted` | same |

- **Shape carries the state, so colour is never alone.**
- **Contrast against `--card`** (#ffffff light, #2d2d2d dark), light / dark:
  danger 4.98 / 4.96, warn 4.24 / 7.96, primary 5.57 / 6.2, success 4.12 /
  5.82, muted 5.74 / 4.83. Every figure clears the 3:1 non-text floor.
- **The glyph is `role="img"`** with `aria-label` the `activityWords` text of
  the session that speaks (see the row's second line), or "Not started".
- **Its box is an ornament dimension**, set in the component's own CSS — the
  one allowed exception to "tokens only".
- **Throttled moves from `danger` to `warn`**, because it heals itself at a
  known time: the cap resets on the clock, and nobody has to act.
- **`ACTIVITY_TONES` is not changed.** It types a `BadgeTone`, which has no
  warn; `runnerStrip` and `goToWork.ts` keep their badges and their danger
  throttled. `RunnerGlyph` owns its own state-to-token map.

### The row

**`RunnerRow` is one `<Link>` to `/runners/:name`**, inside a `<ul>` in `<Card
flush>`. It carries `aria-current="page"` when selected (see
[Desk](#desk)).

- **Line 1** is the glyph, the name (`hatch-runner-name`), and then, right
  aligned, a muted `Badge` `x2` when more than one session is live and a `Badge`
  `revoked` when the runner is revoked, and one danger `Badge` `failing` when it
  has a current failure (`runner.failures` is not empty) - one, however many
  rows; what failed is on its page, under **Failing** and **Earlier**.
- **Line 2** is `--t-label`, muted, one line with an ellipsis, and the full text
  in `title`. By state:
  - working draws the claim key as plain text — the row is already a link —
    then " - " and the last line, with "+1 more" when several sessions work;
  - idle: "Idle - seen {agoPhrase}";
  - paused, throttled and out of usage draw the `activityWords` text;
  - gone: "Gone - last seen {agoPhrase}";
  - none: "Not started".
- **Line 3** is `--t-micro`, muted: the owner (`for`, or "no owner"), then a
  " · " and the host — the one distinct host of its live sessions, or "{n}
  machines". With no sessions the host is omitted. The image follows the same
  way, and a runner that refuses models ends the line with `refuses fable,
  haiku` (`refusedLabel`); an empty list adds nothing.
- **Which session speaks on line 2** is, among the sessions at the winning rank,
  the most recently heard. `activityWords` is that session's. Working draws its
  claim key and `line` (the key alone when `line` is null), and "+{n-1} more"
  counts the *other working* sessions.
- **`agoPhrase`** is the one in
  [`lib/claim.ts`](../src/Hatch.Web/apps/hatch/src/lib/claim.ts), and "seen"
  reads the runner's `lastSeenAt`: the newest of its heartbeat row and every
  session it has had, ended ones included, null for a key never heard from.
- **Drift badges (`Behind`, `Rebuild`) are not on the list.** They belong to the
  detail.
- **A revoked row** uses the same glyph rule and no special case.

### Sort

**The sort is done at render**, not trusting the server's order.

- **Runners with a live session come first**, then the rest.
- **Inside each group**, `lastSeenAt` descending (null last), then name
  ascending.
- **Revoked runners come last**, in a collapsed `<details>` "Revoked (n)", the
  same row, muted. When `:name` is a revoked runner the `<details>` renders
  `open`, so the `aria-current` row is never hidden. With no revoked runners
  there is no `<details>`.
- **Host grouping and `HostTotal` leave the page.** The host is a fact on line
  3 of the row, not a heading over it.

### Create runner

- **It sits in `PageHeader`'s `actions` slot on the list header**, as `Button
  variant="primary"`. It is drawn for an admin or a signed-in user, and absent
  with the wall off (see [Who sees what](#who-sees-what)).
- **On the phone `actions` wraps under the title.** `PageHeader.css` today is
  `display: flex` with no wrap and `actions` at `flex: none`, so nothing wraps.
  The requirement: below `PHONE_QUERY` the header wraps and the actions drop
  beneath the title. That is a `@hatch/ui` change, for HA-1942, and HA-1983
  lists it among the components.
- **The empty state repeats it** as `action` (see [Empty
  states](#empty-states)).
- **It is on the list header only.** On the phone `/runners/:name` draws no
  layout heading (see [Phone](#phone)), so the button is absent there.

## The detail

The detail is the right pane on the desk and `/runners/:name` on the phone —
five `<Card>` sections, each headed `<h2 className="hatch-section-title">`, in
this order: Identity and key, What it may work, Bounds, Live sessions, Recent
sessions. Each section owns its own save and its own refusal line; nothing
here repeats [Who sees what](#who-sees-what).

### Identity and key

Name, prefix (`<code>`), `createdAt`, and last used —
`lastUsedLabel(lastUsedAt)`, today in
[`lib/apiKeys.ts`](../src/Hatch.Web/apps/hatch/src/lib/apiKeys.ts), folded into
[`lib/runners.ts`](../src/Hatch.Web/apps/hatch/src/lib/runners.ts) — are muted
text here, never inputs; `rotatedAt` and `revokedAt` draw only when set. **The
header line beside the name carries `Behind`** when any live session's
`boardDrift === 'Behind'` and **`Rebuild`** when any live session's
`sourceDrift === 'Behind'` — both move from the runner to the session (HA-1937's
`revision`/`sequence`/`builtAt`/`sourceRevision`/`sourceSequence`).

- **Owner** is a `<select>` of people and "nobody", admin only, saved on
  change and disabled while saving —
  [`ApiKeysPage.tsx`](../src/Hatch.Web/apps/hatch/src/pages/ApiKeysPage.tsx)'s
  `changeOwner`/`setApiKeyOwner` pattern, becoming `PUT
  /api/runners/{name}/owner` (HA-1936). Everyone else, a user on their own
  runner included, reads it as text: `for`, or "no owner".
- **`Rotate key`** (`Button`, default `secondary`) and **`Revoke`**
  (`variant="danger"`) are for an admin on any runner and for a user on their
  own, and absent on a revoked runner.
  Confirmations belong to HA-1982 ("Creating, rotating and revoking"); this
  section only places the buttons.
- **A failed save draws `text-danger` inside this `Card`**, never at the
  page's top: `RunnersPage.tsx`'s `topRefusal` line is dropped entirely, and
  every section below states its own refusal once, where its own control is.

### What it may work

Three editable fields in one `.hatch-field-grid`, saved together: Tags
(`RunnerTagsField`, one per line, empty is any runner), Under (plain input,
hint "An epic to stay inside, like AER-930. Empty is the whole board.", with a
link to `/issues/{under}` beside it when set — `BoundsSummary`'s under-link,
lifted here) and Refuses models (`RunnerTagsField` again, one per line, empty
refuses none; its hint says it binds on the board's very next dispatch read,
not on the next heartbeat the way tags do). `Button variant="primary"` "Save
settings" and "Revert" — `BoundsForm`/`boundsOf`/`boundsChanged`'s pattern,
narrowed to `{ tags, under }` and its own PATCH, plus the refused models on
their own `PUT /runners/{name}/refused-models` (`saveRunnerSettings`), sent
only when that list changed and only after the PATCH went through. An entry
the shared normaliser would refuse (`lib/runnerModels.ts`, a port of
`RunnerModels.Normalise`) is refused in the card with the API's own sentence
before either request is sent. A caller who cannot edit reads `Refuses: fable`
(or `Refuses: nothing`) beside `Tags:` and `Under:`.

- **Below, read-only "Declared by its sessions"**: Projects is the union of
  every live session's declared `projects` ("every project" when none; hint
  "Does not change the merge train", today's `RunnerProjectsField` hint —
  projects stop being PATCHable, HA-1938). Dangerous is Yes/No per live
  session, one line per `where` (Yes when that session's `refusesDangerous` is
  false, i.e. `--dangerous` is `on`). Closing sentence: "From `--project` and
  `--dangerous` on each loop. Not editable here."
- **`under` is drawn once, here** — Bounds opens with "Also held under
  {under}", linked, instead of redrawing it (HA-1941).

### Bounds

The five ceilings in `.hatch-field-grid`: Max runs, Max spend, Max tokens this
run, Max tokens per hour, Until (`MomentField`) — `BoundsForm`'s fields, with
`tags`/`projects` dropped (moved to [What it may
work](#what-it-may-work)) and `under` reduced to an opening echo: "Also held
under {under}", linked, when set.

- Intro line: "Ceilings. A session's own flags narrow these and never raise
  them."
- **A sum line above the fields**, over live sessions: runs,
  `moneyPhrase(spend)`, `compactTokens(tokens)`, `compactTokens(tokens this
  hour)` — `groupByHost`'s `totalRuns`/`totalSpent` reduce, widened to tokens.
- **`(default)` beside the label itself**, not just the hint, when
  `maxTokensSource`/`maxTokensPerHourSource` is `'default'`: `<Field
  label={<>Max tokens this run{isDefault && <Text tone="muted"> (default)</Text>}</>}
  hint={tokenFieldHint(...)}>`; `tokenFieldHint` is unchanged.
- Saved on a button only — "Save bounds"/"Revert", `BoundsForm`'s pattern
  narrowed to the five.
- **Refusal routing**: a `400` naming a token flag (`tokenFieldOf`) draws as
  that field's `Field error` (today's `formRefusal`); every other refusal is
  `text-danger` above this section's save row, never at the page's top.

### Live sessions

- **Heading row**: `Pause all`/`Stop all` draw when `canControl` and at least
  one live loop session. `Stop all` opens a `Modal` "Stop {n} sessions after
  their current increment?" with `Leave it`/`Stop all` —
  `ApiKeysPage.tsx`'s revoke-modal shape. `Pause all` opens no modal.
- **Multi-host note**: sessions spanning more than one distinct `host` draw a
  new `.hatch-runner-note` (`--warn-bg` ground, `--warn-ink` text) listing the
  hosts: "This key is in use from {n} machines. Tags and bounds are per
  runner, so a key is meant to be one machine."
- **One `<li>` per live session**, ordered `startedAt` ascending then `where`
  (blocks never reorder as they beat): a head (glyph, `where` in `--mono`,
  state words, `agoPhrase(lastSeenAt)`); a claim line (the claim key as a
  link, its last `line`, or muted "nothing yet" — today's `Row` third cell);
  controls (Pause/Resume, Stop after this one, order controls — lifted
  verbatim from `Row`, acting on the session's id rather than the runner's
  name); runs, spend, and `TokenBudget` (widened from `Runner` to a session's
  `maxTokens`/`maxTokensPerHour`/`tokensUsed`/`tokensLastHour`/sources);
  effective bounds (the session's narrowed
  `under`/`maxRuns`/`maxSpend`/`maxTokens`/`maxTokensPerHour`/`untilAt`,
  `BoundsSummary`'s phrasing minus tags/projects); and a closed `<details>`
  "Machine": `host`, `os`/`arch`, `agent`/`agentVersion`, CLI build
  (`runnerBuildLabel`), `username`, `ip` ("as the server saw it"), `container`,
  `startedAt`, declared `projects` and dangerous Yes/No, `repositories`
  (`repositoriesLabel`), `drives` (`drivesLabel`) — null fields omitted, for an
  older CLI (HA-1940).

### Recent sessions

Omitted entirely when empty, by the renders-nothing discipline. A `<Table
scroll>`: Where, Kind, Started, Ended, Runs, Spent, Tokens; newest first, at
most 20 — the server's own retention (HA-1937); no controls.

## Creating, rotating and revoking

The three writes that touch the key itself, and the one panel that shows a
secret. Each decision is stated once here; the buttons that open the two
confirmations are placed by [Identity and key](#identity-and-key), and who may
press them by [Who sees what](#who-sees-what).

### Create

`Create runner` opens a `Modal` at its default width, the actions in its
`footer`. An admin's form has two fields and no more; a user's has one.

- **`Field` Name** is prefilled from `GET /api/runners/suggest-name`, with
  the hint "A name from the cast list; yours to change. It is the runner's
  identity and cannot be renamed". A `Suggest another` secondary button beside
  it asks again and replaces what is in the field.
- **`Field` Owner** is a `<select>` of people and "nobody", defaulting to the
  caller's own person, as
  [`ApiKeysPage.tsx`](../src/Hatch.Web/apps/hatch/src/pages/ApiKeysPage.tsx)
  does with `getAuthMe().personId`. An admin's only. A user's dialog has no
  Owner field and reads neither the people nor `getAuthMe`: one muted line says
  "The runner will be yours." followed by the same hint, and Create sends no
  `ownerPersonId`, so the runner is the caller's.
- **There are no tags here.** They are set on the detail afterwards (see [What
  it may work](#what-it-may-work)).
- **The footer is Cancel and Create.** Create is `variant="primary"` with
  `loading`, and is disabled while the trimmed name is empty or longer than
  `MAX_NAME_LENGTH` (120, today in
  [`lib/apiKeys.ts`](../src/Hatch.Web/apps/hatch/src/lib/apiKeys.ts)). The
  constant is named, not the file, so the sentence survives the move to
  `lib/runners.ts`. The Name input is reached by Tab: the modal focuses its
  panel, as every `Modal` does.
- **A refusal** (409 duplicate, 400, 403) is a `text-danger` line in the modal,
  above the footer. The form keeps what was typed and the modal stays open.
- **On success** the modal closes, the page navigates to `/runners/:name`, and
  the secret panel shows there.

The call is `POST /api/runners` (HA-1936), which answers the new secret
once, with `Cache-Control: no-store`. A revoked name stays taken: creating
another runner needs another name, which is the server's 409.

### The secret panel

A `Card` at the top of that runner's detail, above Identity and key, on the
phone as on the desk. Its heading is "New secret for {name}". Its text is
"Shown once. Copy it now: it is kept nowhere you can read it, and reloading this
page loses it."

Then three `Command`s, in this order:

1. `{secret}`
2. `hatch config --origin {window.location.origin}`
3. `hatch config --key {secret}`

The `hatch config --key` command goes last because it needs an origin set first, as
`RunnerPage` does today. Under them: "Or run `hatch config` and paste the key at the prompt, which
keeps it out of your shell history." `Done` dismisses the panel.

- **The secret lives only in the layout's `useState`.** It is never in storage,
  never in the URL, never in router state.
- **It is cleared by `Done`, by leaving the `/runners` routes, and by a
  reload.** Nothing brings it back, because nothing else holds it.
- **Rotation reuses the panel**, with one more sentence: "The old secret stopped
  working when this was made."

### Rotate

`Modal` "Rotate {name}'s key?". Body: "A new secret is made now and the current
one stops working at once. Every loop using it is refused on its next call until
it is given the new secret. The name, owner, tags, bounds, sessions and history
carry over. The new secret is shown once."

- **The footer is `Leave it` and `Rotate key`.** `Leave it` is secondary and
  first. `Rotate key` is `variant="primary"` with `loading`: a rotation is
  recoverable, so it is not drawn as danger.
- **A failure draws `text-danger` inside the modal,** which stays open.
- **On success the modal closes** and the secret panel shows the new secret.

The call is `POST /api/runners/{name}/rotate` (HA-1943), which answers the
new secret once, as create does.

### Revoke

`Modal` "Revoke {name}?". Body: "Anything using this key is refused from the
next call. The runner, its tags, history and attribution stay, marked revoked,
so the audit trail can still name it. To replace a leaked secret and keep the
runner working, rotate instead."

- **The footer is `Leave it` and `Revoke`.** `Leave it` is secondary and the
  first button in the footer, so it is the first Tab stop: the modal focuses its
  panel and no control in it, so Enter never lands on `Revoke`. `Revoke` is
  `variant="danger"` with `loading`.
- **A failure draws `text-danger` inside the modal,** which stays open.
- **There is no typed-name confirmation,** consistent with today's page. The
  body's last sentence, which points at rotate, is the guard against revoking
  when a leak was the reason.

The call is `POST /api/runners/{name}/revoke` (HA-1936), which stamps
`RevokedAt` and ends no session of its own - the body above says only what is
actually true of it.

## Components

Every name below exists on `main` today, or sits under **New** or **Moved**.
Paths are under [`src/Hatch.Web`](../src/Hatch.Web): `@hatch/ui` is
`packages/ui/src`, the app is `apps/hatch/src`.

- **Reused unchanged, `@hatch/ui`:** `Card` (`flush`), `Table` (`scroll`),
  `Modal` (`footer`), `Field`, `Button` (`as={Link}`), `Badge`, `Text`,
  `EmptyState`.
- **Changed in `@hatch/ui`, CSS only:** `PageHeader`. `PageHeader.css` wraps
  below `PHONE_QUERY` so `actions` drop under the title (see [Create
  runner](#create-runner)). There is no new `@hatch/ui` component and no new
  token: `--warn-bg`, `--warn-ink`, `--primary-bg`, `--t-label`, `--t-micro` and
  `--sp-5` all exist.
- **Reused, `apps/hatch/src`:** `components/Command`, `RunnerTagsField` and
  `MomentField`; `lib/useRunners` (`POLL_MS` stays 20 s), `lib/useMe` and
  `usePhone` (`lib/viewport`). From `lib/runners.ts`: `boundsOf`,
  `boundsChanged`, `boundsProblem`, `boundsRequest`, `tokenBudget`,
  `tokenFieldHint`, `tokenFieldOf`, `activityWords`, `orderSentence`,
  `isIssueKeyShape`, `runnerBuildLabel`, `repositoriesLabel` and `drivesLabel`.
  `agoPhrase` (`lib/claim.ts`); `moneyPhrase` and `compactTokens`
  (`lib/workLog.ts`). `ACTIVITY_TONES`, `runnerStrip` and `goToWork.ts` are
  untouched.
- **Moved into `lib/runners.ts`:** `lastUsedLabel` and `MAX_NAME_LENGTH`, today
  in `lib/apiKeys.ts`.
- **Reworked:** `runnerActivity` and `activityWords` take a session as well as a
  runner, so `goToWork.ts` keeps calling them with a runner. `Row`'s controls
  become `SessionControls`. `TokenBudget` widens from a runner to a session.
  `BoundsSummary` becomes a session's effective bounds minus tags and projects.
  `RunnerDetails` becomes the closed "Machine" `<details>`. `BoundsForm` splits
  into a settings form (`{ tags, under }`) and a bounds form (the five
  ceilings). These four live in `pages/RunnersPage.tsx` today and move out with
  it.
- **New, app-side (`components/`):** `RunnersLayout`, `RunnerList`, `RunnerRow`,
  `RunnerGlyph`, `RunnerDetail`, `SessionBlock`, `SessionControls`,
  `RecentSessions`, `CreateRunnerDialog` and `SecretPanel`.
- **New CSS, `App.css`, tokens only:** `.hatch-page--split`,
  `.hatch-runner-note`, and the glyph's own box, which is the one ornament
  exception. Existing classes are reused: `hatch-page`, `hatch-section-title`,
  `hatch-field-grid`, `hatch-runner-name` and `hatch-reorder--wrap`.
- **Removed:** `pages/RunnersPage.tsx` and its test, `pages/ApiKeysPage.tsx`,
  `lib/apiKeys.ts` and its test, `groupByHost`, `HostTotal`, and
  `components/RunnerProjectsField.tsx` with its test (`RunnersPage` is its only
  user). Also the `/api-keys` route in `App.tsx`, its `adminOnly` row in
  `lib/nav.ts`, the `'/api-keys'` key in `docsCoverage.nav.test.ts` `SCREENS`,
  and the `/api-keys` assertions in `lib/nav.test.ts`.
- **Kept:** `pages/RunnerPage.tsx` (`/runner`, "Get the runner") and
  `StatusRunnerTagsField`. The `ApiKeysPage` mention in a `lib/hatchSettings.ts`
  comment is reworded.

## Building it

The order HA-1942 follows. Each step leaves the build and the tests green.

1. `lib/runners.ts`: rank, per-session activity, live/gone, sort,
   `lastUsedLabel` and `MAX_NAME_LENGTH`, with tests.
2. `RunnerGlyph`, `RunnerRow`, `RunnerList`, `RunnersLayout`, the nested routes
   in `App.tsx`, `.hatch-page--split`, and the `PageHeader` wrap.
3. `RunnerDetail`, read-only: Identity, What it may work (read), Bounds (read),
   `SessionBlock` and `RecentSessions`.
4. Settings and bounds editing: two forms, each with its own PATCH and its own
   refusal.
5. `SessionControls`, Pause all, and the Stop all modal.
6. `CreateRunnerDialog`, `SecretPanel`, the owner select, rotate and revoke.
7. Remove the old pages and files under **Removed**, the nav row and the
   `docsCoverage.nav` mapping, and update `watching-the-loop.md` and
   `people-roles-and-keys.md` (grep `apps/hatch/docs` for `api-keys` and "API
   keys").

**Tests:**

- **A rank table in `lib/runners.test.ts`:** each of gone, out of usage,
  throttled, paused, stopping, working, idle and none, plus silence beating
  usage.
- **`RunnerGlyph` names each state in its `aria-label`.**
- **The list:** its sort, the three empty states, and the three role variants
  (admin, owner, viewer; wall-off draws owner), and who gets Create runner.
- **The create flow** shows the secret once with both commands in order, and
  drops it on Done.
- **A revoked runner has no actions.**

**Renders:** per [`docs/browser-testing.md`](browser-testing.md), `/runners` and
`/runners/:name`, on desk and `iPhone 14 Pro`, in light and dark, for: empty,
one working runner, a gone runner, the create flow through the secret, and a
revoked runner. The ticket gets the page, the profile and what was seen.
