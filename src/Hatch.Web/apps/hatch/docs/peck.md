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
- A route of the API that exists only for Peck refuses, and says that an admin
  can turn Peck on in Settings.
- `GET /api/peck` still answers any signed-in person or key with whether Peck is
  on. See [the API reference](api-reference#peck).

Turning Peck off deletes nothing. Turn it on and the page is back as it was.

The server that took the change shows it at once. Any other server of the same
Hatch shows it within 30 seconds.
