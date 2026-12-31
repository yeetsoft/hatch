---
title: Hatch on your phone
section: Start here
order: 30
summary: Installing Hatch as an app on a phone, and what it can and cannot do there.
---

**Android, Chrome.** Open `<your-hatch-origin>/`, sign in if the
wall is up ([the wall, off, on and required](the-wall-off-on-and-required)), then
menu (⋮) → **Install app**. An icon named Hatch lands on the home screen;
opening it shows a splash screen, then your home screen - the board,
unless you chose Ambitions in Settings - full-screen, with no address bar.

**iPhone, Safari.** Open the same address, then Share → **Add to Home
Screen**. From iOS 26 every home-screen site opens as a standalone app, with
nothing further to turn on. On an earlier iOS the icon still appears, but
opens inside Safari with the usual browser bar.

**Desktop, Chrome or Edge.** The address bar itself offers to install Hatch —
an icon at its right edge, or the browser's own menu.

## What to expect

Installed, Hatch opens full-screen, with no browser bar. A Hatch link tapped
elsewhere — a pull request in the GitHub app, a ticket key in a chat — opens
in the already-running app, once Android has been told the app may answer
for it (next); on iOS it cannot be, see *What iOS cannot do* below. A link
that leaves Hatch still opens outside it, in a tab that closes back to the
app rather than stacking up behind it. Everything Hatch does stays in that one
window — a card's summary, a move, the key a confirmation shows — and **Back**
returns to exactly where you were.

At phone width the board draws **stacked**: each column is a collapsible
section, one under another, with the shipped and shelved columns starting
collapsed. **Full board**, inside **Filters** (below), brings back the usual
side-by-side columns. While the board is full, **Stacked view** sits above the
columns, in sight with **Filters** closed, and brings the stacked board back.
The choice is remembered per browser (in `localStorage`, under
`hatch.board.phone-view`), and stacked is the default. On an iPhone the home
screen app remembers its own choice, apart from Safari's. Off the phone the
board is always the full one.

After the last column the stacked board has one more section, **Parking Lot**,
with the number of tickets parked. It holds every paused ticket, which is not in
its column, and it starts closed. Open, it groups the cards under each column's
dot, name and count, and a tap on a card opens the issue. With nothing parked
there is no section. [The Parking Lot](the-board-and-its-columns#the-parking-lot)
says what goes in it.

**The bar.** The bar is the same at every width, folded as far as it must be.
What fits stays in it, and it folds in this order:

1. The project level pills go. The project control and its list still show
   each level.
2. Track, Agents and Manage fold into the **Menu** button.
3. New issue drops its word and keeps its plus.
4. The usage battery shrinks to a square of its colour, with no percentage.
5. The attention control shrinks to the robot, with one dot while anything
   waits.
6. [Peck](peck) and the clocked-in time, the Assistant and Search join the head
   of the **Menu** button's list.
7. The project control turns compact: **All**, or the first project's key and
   a **+N** for the rest.
8. The battery moves under the gear.
9. The attention control moves under the gear.

It measures what it holds, so it refolds by itself when a count, the battery,
Peck or a clock-in changes, and controls come back when there is room, on a
turned phone for one. A folded control is not drawn, so Tab does not stop on it
where it was.

The small battery is a square of its colour with the glyph. The small attention
control is the robot alone, with no **Clear** and no counts, and one dot at its
top right while anything waits: red for a failing trunk build, a deadlock or a
runner out of usage, amber for a question, and white for anything else, a
review included. At rest there is no dot. Both squares are 36px, 44px under a
finger. Their names, their tooltips and the panel are the same as on a desk, so
a screen reader still hears the full sentence.

Under the gear, each is a row at the top of the gear's panel, the attention row
above the usage row. The usage row is the battery's colour square and its
percentage, and it opens the same usage dialog; it is absent when no battery
reports. The attention row is the robot, its dot and the full sentence, and
pressing it opens the attention panel under the right end of the bar. While the
robot is a row and anything waits, the gear carries the same dot, and its name
adds the sentence: **Settings and theme, 2 questions to answer**.

Under the top bar the board draws one line: the search box, which takes the
spare width, and a **Filters** button at its right end. The line never wraps.
Press **Filters** and a section opens under it, as wide as the page; press it
again and it closes. The button says whether it is open, and while a filter is
set it is tinted and the count (*N of M*) sits beside it. The section starts
closed every time the board opens, and the choice is not remembered. In the
installed app the open section is at most two fifths of the screen and scrolls inside
itself, so the columns keep room. It holds three groups, in this order:

1. The filters (**Category** and **Assignee** among them, in that order), with **×** (Reset filters) while one is set.
2. **Go to Work** or **Pause**, with the line saying what your runners are
   doing, and the **Start one at login** link when you have no runner. Neither
   is drawn while the section is closed.
3. **Work queue**, **Flow view** (on the full board only), **Merge trains**,
   **Health strip** and, while the board is stacked, **Full board**. The four named
   buttons carry their names in words, because a phone has no hover to show a
   tooltip.

The work queue and the merge trains still open with the section closed: `>queue`
and `>trains` in [the console](the-board-and-its-columns#the-console), and
arriving from another page's `>queue` or `>trains`, all open them. The merge
trains fill the phone's screen.

On a phone the top bar stays at the top of the screen as a page scrolls, so
New issue, the projects in scope and what is waiting on you are always one
press away. On most phones the bar holds, from the left, the logo, the **Menu**
button, the projects in scope, New issue, the battery, the attention control
and the gear; a wider one keeps more of it. On the narrowest, the projects in
scope give way last: their words are clipped, and pressing them still opens the
whole list. The one exception to the bar staying put is the board in the
installed app, whose page does not scroll: its columns do, under the bar.

The pages are behind the **Menu** button: Track, Agents and Manage under those
headings. Once the bar has folded that far, the button also leads with
**Assistant**, where you [talk to your own runner](the-assistant), then
**Search** and, while Peck is on, **Peck** and the clocked-in time. Then, while
a reply you have not seen is waiting, the button carries a white mark and the
Assistant row a coloured dot; while a runner is held, both are amber. The
button's name says which. The gear holds what it holds on a desk: the theme,
**Settings**, **Docs** and the rest, and the usage and attention rows above
them once those have folded. It carries no mark for the Assistant.

On a phone the board opens on what is waiting on you, with the columns stacked
one under another instead of side by side. **Full board**, inside **Filters**,
brings the columns back side by side, and **Stacked view**, above those columns,
returns to the stack. The choice is remembered per browser. The plus in the top bar
opens New issue, on every page; the dialog opens with no field focused on a
touch screen, so the keyboard stays down until you tap a field. A phone has
one New issue dialog, a sheet as wide as the screen, and no **Another new
issue** button: the side-by-side dialogs are for a desk.

The health strip above the board is one row of five numbers on a phone: moved,
in flight, oldest, waiting and runners, each with a short line under it and no
charts. When nothing waits on you, the waiting cell is 0 in the good tone over
how long the board has been clear in a short form, "clear 3h 20m", or "clear
30d+" at the read's limit; the stacked tile says the same as the desk. Tap the row and it opens into the full tiles, stacked one under another, with
the window control (**2h** to **24h**) above them; tap it again and it closes.
Tap a tile - on its chart or anywhere that is not a link - and the same
dialog the desk opens covers the width of the screen, with the chart drawn
large and its controls at least 44px tall; all five tiles open one, Runners
included, whose dialog lists every runner's lane and scrolls when there are many. Its **✕**, or a tap on the strip of page above it,
closes it and puts you back on the tile. The dialog's window control is the
strip's. On the open Oldest in flight tile, the warning sign and the "N past
normal" beside it are two more controls, each at least 44px tall: with one issue
past normal a tap opens that issue, and with more it opens the dialog with its
list narrowed to the issues past normal, scrolled into view.
It starts closed each time the board opens, and the window you pick is the
same one the desk remembers. The button that hides the strip altogether is
inside **Filters**, not in the header, so the header stays on one line.

## Letting it own links on Android

Until Android is told which installed app may answer for this origin, a
link tapped elsewhere still opens the browser. Two values do that, set once
per phone:

- **The package name** — `chrome://webapks` in Chrome, off Hatch's entry.
- **The certificate fingerprint** — off the installed package.
  `adb shell pm path <package>` finds its APK, then `apksigner verify
  --print-certs` on that file prints the certificate; any on-device package
  inspector that shows a signing certificate's SHA-256 does as well.

Both are a deploy-time setting: `HATCH_ANDROID_PACKAGE` and
`HATCH_ANDROID_CERT_FINGERPRINT`, in the same `.env` file beside
`compose.yaml` as
[putting a front door on it](the-wall-off-on-and-required#putting-a-front-door-on-it). Give the two
values to whoever runs this Hatch.

Once they're set and the stack restarted, reinstalling the app makes Android
re-check, or `adb shell pm verify-app-links --re-verify <package>` from a
computer with the phone attached. Once it worked, Settings → Apps → Hatch →
**Open by default** shows the origin as *verified*, which is how you know. If
verification never takes, **Add links** on that same screen always works
instead.

## What iOS cannot do

A home-screen web app on iOS cannot register for a domain's links at all —
that needs a native app, which this isn't. A link tapped in another app
always opens Safari, installed or not; Hatch itself is only ever reached by
tapping its own icon.

Installing Hatch claims every path on its origin: the manifest's `scope` is
`/`, the whole address. [Peck](peck) lives under it, at `/peck/`, with a
manifest of its own, and [installs on its own](peck#install-it).
