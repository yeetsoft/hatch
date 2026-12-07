// Peck's service worker: it keeps Peck's own files, so the app opens with no
// signal. Hatch is asked for the page first every time, so a deploy still shows
// at once, and only Hatch's own answer counts: every one carries
// Hatch-Revision (HatchRevisionMiddleware, ahead of the wall), so anything
// without it - a proxy's error, a Wi-Fi sign-in page - is treated as no signal.
// Nothing under /api/ passes through here, and the device's database is never
// touched.
//
// Written by hand and served as written, apart from the two lines the build
// fills in (vite-plugin-peck-worker.mts).

// [url, hash] for every kept file.
const KEEP = /*peck:keep*/ []
const CACHE = /*peck:name*/ 'peck-keep-dev'

const PREFIX = 'peck-keep-'
const REVISION = 'Hatch-Revision'

const scope = new URL(self.registration.scope)
const PAGE = scope.pathname + 'index.html'
const kept = new Set(KEEP.map(([url]) => url))

// A new version waits behind the one in use. Nothing here activates it: only
// the page may ask, with TAKE_OVER, and it asks at a quiet moment
// (src/lib/newVersion.ts), so a page never has its files swapped under it.
// There is no clients.claim: a window that was open stays with the version it
// began with, and the page reloads once the switch is done.
const TAKE_OVER = 'peck:take-over'

self.addEventListener('install', (event) => {
  event.waitUntil(install())
})

self.addEventListener('message', (event) => {
  if (event.data && event.data.type === TAKE_OVER) self.skipWaiting()
})

self.addEventListener('activate', (event) => {
  event.waitUntil(deleteCaches((name) => name !== CACHE))
})

self.addEventListener('fetch', (event) => {
  const { request } = event
  if (request.method !== 'GET') return

  const url = new URL(request.url)
  if (url.origin !== scope.origin || !url.pathname.startsWith(scope.pathname)) return

  if (isPageLoad(request, url)) {
    event.respondWith(loadPage(event))
  } else if (kept.has(url.pathname)) {
    event.respondWith(fromCache(url.pathname).then((copy) => copy ?? fetch(request)))
  }
})

/** All of the files or none of them. */
async function install() {
  const files = await Promise.all(
    KEEP.map(async ([url]) => {
      const response = await fetch(url, { cache: 'reload', redirect: 'error' })
      if (!response.ok || !response.headers.has(REVISION)) {
        throw new Error(`Hatch did not serve ${url}`)
      }
      // Read now, so a body nobody is reading never holds up the next file.
      await response.clone().arrayBuffer()
      return [url, response]
    }),
  )

  // A cache already under this name belongs to a worker that may be serving
  // from it, so a failure here leaves it alone.
  const existed = await caches.has(CACHE)
  try {
    const cache = await caches.open(CACHE)
    await Promise.all(files.map(([url, response]) => cache.put(url, response)))
  } catch (error) {
    if (!existed) await caches.delete(CACHE)
    throw error
  }
}

/** A load of the app itself, rather than of one of its files. */
function isPageLoad(request, url) {
  if (request.mode !== 'navigate') return false

  const last = url.pathname.slice(url.pathname.lastIndexOf('/') + 1)
  return !last.includes('.') || last === 'index.html'
}

/** Hatch first; the kept page only where Hatch did not answer. */
async function loadPage(event) {
  let response
  try {
    response = await fetch(event.request)
  } catch (error) {
    const copy = await fromCache(PAGE)
    if (copy) return copy
    throw error
  }

  // A redirect, to sign-in most often. The browser follows it; what it says is
  // hidden from here, so Hatch is asked again in a way that can be read.
  if (response.type === 'opaqueredirect') {
    event.waitUntil(probe())
    return response
  }

  if (!response.headers.has(REVISION)) return (await fromCache(PAGE)) ?? response

  if (isGone(response)) event.waitUntil(standDown())
  return response
}

/**
 * A person who is no longer a User is redirected when they load a page, and gets
 * a 404 on any other read. Signed out answers 401, which keeps the files.
 */
async function probe() {
  try {
    const response = await fetch(PAGE, { cache: 'no-store', redirect: 'manual' })
    if (isGone(response)) await standDown()
  } catch {
    // No answer says nothing about Peck.
  }
}

/** Hatch itself saying Peck is not there for this person. */
function isGone(response) {
  return response.status === 404 && response.headers.has(REVISION)
}

/** Removes this worker and the files it kept, and nothing else. */
async function standDown() {
  await self.registration.unregister()
  await deleteCaches(() => true)
}

async function deleteCaches(which) {
  const names = await caches.keys()
  await Promise.all(
    names.filter((name) => name.startsWith(PREFIX) && which(name)).map((name) => caches.delete(name)),
  )
}

/** From this version's cache alone, and without making one that is not there. */
function fromCache(path) {
  return caches.match(path, { cacheName: CACHE })
}
