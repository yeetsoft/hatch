---
title: The public demo
section: Deploying and operating
order: 70
summary: What the demo is, how it is built and run, where the site publishes it, what keeps it honest, and how to change its sample.
---

The **demo** is Hatch with nobody behind it. It is the real web app, running
in a visitor's browser against a fake backend that lives in the page. The
project it shows is invented. Nothing a visitor does is saved, and no server
is involved: it is plain files, so any static host can serve it.

It is published with the project's public site. A person who has not
installed Hatch can click through a board, open a ticket and read the docs
before deciding anything.

## What it is

The demo has its own entry, `apps/hatch/src/demo/main.tsx`. It does three
things, in this order:

1. It installs the fake backend (`installDemoBackend`, in
   `src/demo/backend/install.ts`). That replaces `window.fetch`. A request
   under `/api/` is answered in the page, from an in-memory copy of the
   sample. Any other request goes to the real `fetch`.
2. It draws a banner over the app saying that nothing here is saved
   (`DemoBanner.tsx`).
3. It imports the app's own `main.tsx`, which starts the app as it always
   does. The app does not know it is talking to a fake.

A write, such as moving a ticket or posting a comment, changes the in-memory
copy and nothing else. A reload brings back the frozen state, as the sample
has it. No runner does any work, so nothing moves on its own. The docs need no
server either: they are bundled into the app.

The demo is not part of the app you deploy. Nothing the real `main.tsx`
imports may reach `demo/`, or the fake backend would ship in the real build
and replace `fetch` for nobody who asked. `src/demo/backend/isolation.test.ts`
walks the imports and fails if that happens.

## How it is built and run

The demo has its own Vite config, `apps/hatch/vite.demo.config.ts`, with
`src/demo` as its root and its own `index.html`. The real build's config,
base and output folder are not touched by it.

Two choices in that config are on purpose:

- It leaves out the real build's revision stamp. That stamp copies the build
  machine's `HATCH_*` environment into the page, and a public page must not
  carry it.
- It copies only the favicon, the icons and a rewritten manifest from
  `public/`. Nothing else in `public/` ships with the demo.

Two inputs shape the build. Neither is a `HATCH_*` variable, again on
purpose, because the privacy scan below reads `HATCH_*` values out of the
output and the base is meant to appear there.

| Input          | Default     | What it sets                          |
| -------------- | ----------- | ------------------------------------- |
| `DEMO_BASE`    | `/`         | The path the demo is served from.     |
| `DEMO_OUT_DIR` | `dist/demo` | The folder the files are written to.  |

To build it and look at it on your own machine, run this from the repository
root:

```bash
make demo
```

It runs `npm run demo -w apps/hatch` (`apps/hatch/scripts/demo.mjs`), which
builds the demo under `/hatch/demo/` and then serves the result with
`vite preview`. Set `DEMO_BASE` or `DEMO_OUT_DIR` in the environment to use a
different path or folder.

## Where it is published

The Pages workflow, `.github/workflows/pages.yml`, builds the site in
`apps/site`. The site's `npm run build` finishes by running
`apps/site/scripts/build-demo.mjs`. That builds the demo with `DEMO_BASE` set
to the site's own base path plus `/demo`, into the site's `dist/demo`.

So the demo appears under `demo/` on whatever address your Pages site has,
whether that is a project path or a custom domain: `<domain>/demo/`, or
`<domain>/<project>/demo/`. The workflow also rebuilds when the app, its
docs, the demo's config or the shared UI package change, so the demo does not
fall behind the app. The site's header has a Demo link, and its home page a
"Try the demo" button.

### Deep links

A static host knows only the files it holds. An address such as
`demo/issues/<key>` is not a file, so the host answers with the site's own
404 page, `apps/site/404.html`. That page runs two small pieces of code:

1. `apps/site/src/notFound.ts` and `apps/site/src/demoHandOff.ts` see that the
   address lies under `demo/` and send the browser to the demo, with the
   address in a `demo-path` query value.
2. In the demo, `apps/hatch/src/demo/deepLink.ts` puts the address back
   before the router reads it, so the page opens as it was typed.

Two cases are handled on purpose. A missing asset, a name with a dot in it,
stays a real 404 rather than being sent to the demo. A `demo-path` value
outside the demo's base is dropped, so the link cannot be used to send a
visitor somewhere else.

## What keeps it honest

A public copy of the app can go wrong in two ways: it can leak something real,
or it can drift from the app until it breaks. Tests guard against both.

**The sample holds nothing real.**
`src/demo/sample/sample.privacy.test.ts` fails on an email address, a key, a
host name, an IP address or a file path in the sample. The only domains it
allows are the reserved example ones. `sample.source.test.ts` keeps the sample
typed against the API's own shapes, so a change to a shape fails the build.

**The build holds nothing of the machine that made it.**
`apps/site/src/demoPrivacy.test.ts` builds the demo with a sentinel in every
`HATCH_*` and `GITHUB_*` variable, in the git identity and in a key. It then
scans the output and fails if one of them is there.

**The demo answers what the app asks.**
`src/demo/backend/coverage.test.ts` reads the app's client
(`api/client.ts`, through `clientReads.ts`) and fails when it gains a read that
the fake backend does not answer. A read the demo leaves unanswered has to be
on the list of refusals in that test, with the reason.

**The demo holds only its own files.** `src/demo/demoBuild.test.ts` builds
both the real app and the demo. It fails if the real build holds any of the
demo, or if the demo build holds a file that is not its own or lies outside
its base.

## What the demo cannot do

The demo searches by words only. Its fake backend has no HQL parser of its
own - a second grammar in the page would be one nothing keeps equal to the
server's - so it answers every search with `readAs: 'text'`, and refuses
`mode=hql` with one sentence: "the demo searches by words only - HQL needs a
running Hatch." So the board's **Open in Search** opens, but the demo reads the HQL it
carries as words and finds little.

## Changing the sample

The sample is in `apps/hatch/src/demo/sample/`, and `index.ts` assembles it:
the project, its people, its tickets, their events, the runners, the playbooks
and the rest. It holds source facts only. Cards, rollups, plans and reports
are worked out from those facts by the reads in `src/demo/backend/reads/`, the
way the real API works them out from its tables, so there is one place to
change a fact and the screens follow.

Every date in the sample is a marker from `time.ts`, such as `ago('3h')` or
`ahead('2d')`. The markers are resolved against the moment the page loads, so
the board never looks stale, however old the build is.

One rule governs everything in the sample: **it is all invented**. No real
person, no real project, no real address, host or key, and no copy of a real
installation's data. The privacy tests fail on anything that looks real, but
they cannot tell a made-up name from a real one, so the rule is yours to keep.

When the app starts making a read the demo does not answer, `coverage.test.ts`
fails. Fix it in one of two ways: add an answer in
`src/demo/backend/reads/`, or add the read to the refusals in that test with
the reason the sample cannot answer it.
