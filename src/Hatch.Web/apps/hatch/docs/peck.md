---
title: Peck
section: Start here
order: 35
summary: A second page on the same Hatch, at /peck/, and what it does so far.
---

Peck is a page of its own that ships with Hatch, beside the board. Open it at
`<your-hatch-origin>/peck/`.

It uses the Hatch sign-in. A browser already signed in to the board is signed in
to Peck too, and a browser that is not is sent to sign in and then back to the
Peck address it asked for. Where [the wall is off](the-wall-off-on-and-required),
Peck opens for the person at the machine, or offers **Sign in** if Hatch cannot
tell who is at the browser.

Peck has a look of its own: cream, ink and orange, in its own two typefaces. It
follows your device's light or dark setting, and has no switch of its own. The
first screen says this Hatch has Peck and that nothing is in it yet, with your
initial beside the name in the top bar. Its one button, **See what's next for
Peck**, opens this page.

## Open it from the board

While Peck is on, the board's top bar has a **Peck** link. On a phone it is in
the bar's menu, with the other pages. It opens Peck in the same window, as a
new page: the board does not draw Peck inside itself, and it does not open a
new tab.

While Peck is off, there is no link. If the board cannot tell whether Peck is
on, there is no link either, and nothing else on the board changes.

An installed Hatch stays in its own window when you follow the link, because
its scope covers `/peck/`.

## Install it

Peck installs as an app of its own, named Peck, with its own icon: an egg with
a tick on it, on orange. It sits beside Hatch, and installing one does not
install the other.

**Android, Chrome.** Open `<your-hatch-origin>/peck/`, sign in if asked, then
menu (⋮) → **Install app**.

**iPhone, Safari.** Open the same address, then Share → **Add to Home Screen**.
Sign in if asked.

**Desktop, Chrome or Edge.** Open the same address and use the install icon at
the right of the address bar.

## Working with no signal

Once you have opened Peck with signal, it opens without it, at `/peck/` and at
any address under it. It has nothing of yours to show yet, so it says
**Couldn't reach Hatch.** That stays until lists land. The browser keeps Peck's
files only where Hatch is served over HTTPS, or from the machine you are at.

With signal, Peck asks Hatch for the page first, so a new deploy shows at once.
A new version of Peck never replaces the one you are using. Peck looks for one
when it is opened, when it comes back to the front, and when signal returns. A
new version downloads quietly and waits. It takes over at a quiet moment: when
Peck is opened, before the first screen is drawn, or when Peck goes to the
background and nothing is in use. Text you have typed and not saved, and an
open sheet, count as in use. The page then loads again at the same address, and
the database on your phone is not touched. Closing Peck and opening it again
always brings the new version.

Turning Peck off, or a person no longer being a User, removes the kept files
the next time Peck is opened with signal. A Peck that is off is then not found,
and somebody who is no longer a User is sent to sign in. Having no signal, being
signed out, or an error from something between you and Hatch removes nothing.

## Turn it off and on

Peck is on until somebody turns it off.

An admin does that with the **Peck is on** switch on the board's
[Settings](/settings) page, and turns it back on the same way. Where
[the wall is off](the-wall-off-on-and-required), the person at the machine can.
Everybody else sees on that page whether Peck is on, and cannot change it. A key
or a signed-in person who is not an admin that tries through the API is refused,
and nothing is written.

While Peck is off:

- Every address under `/peck/` is not found: the page, a deep link, the
  manifest, an icon, a script. It is the answer a Hatch built without Peck
  gives.
- A browser that is not signed in is still sent to sign in first.
- The API's [list](api-reference#lists) and [todo](api-reference#todos) routes
  refuse, and say that an admin can turn Peck on in Settings. The issue routes
  the board also calls stay open, for a todo's key too.
- `GET /api/peck` still answers any signed-in person or key with whether Peck is
  on. See [the API reference](api-reference#peck).

Turning Peck off deletes nothing. Turn it on and the page is back as it was.

The server that took the change shows it at once. Any other server of the same
Hatch shows it within 30 seconds.
