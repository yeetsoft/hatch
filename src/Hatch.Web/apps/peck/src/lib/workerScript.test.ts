/* worker/sw.js itself, rendered with a small list and run over a stand-in for
   what a browser gives a service worker. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from 'vitest';
import { renderWorker, type KeptFile } from '../../vite-plugin-peck-worker.mjs';

const ORIGIN = 'https://example.test';
const PAGE = '/peck/index.html';
const SCRIPT = '/peck/assets/app-ABC.js';
const FILES: KeptFile[] = [
  [SCRIPT, 'aaaa'],
  [PAGE, 'bbbb'],
];

const source = renderWorker(readFileSync(new URL('../../worker/sw.js', import.meta.url), 'utf8'), FILES);
const CACHE = /'(peck-keep-[0-9a-f]{16})'/.exec(source)![1];

/** What the worker must never reach for, noted as well as thrown: some of it would be caught. */
let touched: string[] = [];

function forbid(target: object, name: string): void {
  Object.defineProperty(target, name, {
    configurable: true,
    get() {
      touched.push(name);
      throw new Error(`the worker touched ${name}`);
    },
  });
}

const globalDatabase = Object.getOwnPropertyDescriptor(globalThis, 'indexedDB');
beforeAll(() => forbid(globalThis, 'indexedDB'));
afterAll(() => {
  if (globalDatabase) Object.defineProperty(globalThis, 'indexedDB', globalDatabase);
  else Reflect.deleteProperty(globalThis, 'indexedDB');
});

const fromHatch = (body: string, status = 200) =>
  new Response(body, { status, headers: { 'Hatch-Revision': 'abc' } });

/** An answer without Hatch's header: a proxy's, or a Wi-Fi sign-in page's. */
const fromElsewhere = (body: string, status = 200) => new Response(body, { status });

/** A redirect as a worker sees one: nothing in it can be read. */
const hiddenRedirect = () =>
  ({ type: 'opaqueredirect', status: 0, ok: false, headers: new Headers() }) as unknown as Response;

const noSignal = () => Promise.reject<Response>(new TypeError('Failed to fetch'));

type Network = (path: string, init?: RequestInit) => Response | Promise<Response>;

interface Asked {
  path: string;
  init?: RequestInit;
}

interface Read {
  url: string;
  method: string;
  mode: string;
}

let network: Network;
let asked: Asked[];
let stores: Map<string, Map<string, Response>>;
let unregistered: number;
let listeners: Map<string, (event: unknown) => void>;
let failPut: boolean;
let tookOver: number;

const caches = {
  has: async (name: string) => stores.has(name),
  keys: async () => [...stores.keys()],
  delete: async (name: string) => stores.delete(name),
  open: async (name: string) => {
    const store = stores.get(name) ?? new Map<string, Response>();
    stores.set(name, store);
    return {
      put: async (url: string, response: Response) => {
        if (failPut) throw new Error('no room');
        store.set(url, response);
      },
    };
  },
  match: async (url: string, { cacheName }: { cacheName: string }) => stores.get(cacheName)?.get(url)?.clone(),
};

beforeEach(() => {
  touched = [];
  asked = [];
  stores = new Map();
  unregistered = 0;
  listeners = new Map();
  failPut = false;
  tookOver = 0;
  network = (path) => fromHatch(`served ${path}`);

  const self = {
    registration: {
      scope: `${ORIGIN}/peck/`,
      unregister: async () => {
        unregistered += 1;
        return true;
      },
    },
    addEventListener: (type: string, listener: (event: unknown) => void) => listeners.set(type, listener),
    skipWaiting: async () => {
      tookOver += 1;
    },
    clients: {},
  };
  forbid(self, 'indexedDB');
  forbid(self.clients, 'claim');

  const fetch = async (input: string | Read, init?: RequestInit) => {
    const url = new URL(typeof input === 'string' ? input : input.url, ORIGIN);
    asked.push({ path: url.pathname, init });
    return network(url.pathname, init);
  };

  new Function('self', 'caches', 'fetch', source)(self, caches, fetch);
});

afterEach(() => {
  expect(touched).toEqual([]);
});

/** Fires `install` or `activate` and waits as long as the worker asks to. */
async function fire(type: 'install' | 'activate'): Promise<void> {
  const waits: Promise<unknown>[] = [];
  listeners.get(type)!({ waitUntil: (work: Promise<unknown>) => waits.push(work) });
  await Promise.all(waits);
}

/** One request through the worker. `answer` is undefined where it leaves the request to the browser. */
function request(path: string, { method = 'GET', mode = 'cors' } = {}) {
  const read: Read = { url: new URL(path, ORIGIN).href, method, mode };
  const waits: Promise<unknown>[] = [];
  let answer: Promise<Response> | undefined;
  listeners.get('fetch')!({
    request: read,
    respondWith: (response: Promise<Response>) => (answer = response),
    waitUntil: (work: Promise<unknown>) => waits.push(work),
  });
  return {
    answer,
    /** Everything the worker went on to do after answering. */
    async settled() {
      await answer?.catch(() => {});
      await Promise.all(waits);
    },
  };
}

const load = (path = '/peck/') => request(path, { mode: 'navigate' });

/** The files an install would have left, said apart from what the network serves. */
function keep(name = CACHE): void {
  stores.set(name, new Map(FILES.map(([url]) => [url, fromHatch(`kept ${url}`)])));
}

describe('install', () => {
  it('keeps every file in the list, asked for afresh and never through a redirect', async () => {
    await fire('install');

    expect([...stores.keys()]).toEqual([CACHE]);
    expect([...stores.get(CACHE)!.keys()]).toEqual([SCRIPT, PAGE]);
    expect(await stores.get(CACHE)!.get(PAGE)!.text()).toBe(`served ${PAGE}`);
    expect(asked.map(({ init }) => init)).toEqual(FILES.map(() => ({ cache: 'reload', redirect: 'error' })));
  });

  it.each([
    ['an answer without Hatch’s header', () => fromElsewhere('sign in to the Wi-Fi')],
    ['a refusal', () => fromHatch('', 401)],
    ['no signal', noSignal],
  ])('fails on %s and leaves no cache', async (_, answer) => {
    network = (path) => (path === PAGE ? answer() : fromHatch('served'));

    await expect(fire('install')).rejects.toThrow();

    expect([...stores.keys()]).toEqual([]);
  });

  it('leaves no cache when the files cannot be stored', async () => {
    failPut = true;

    await expect(fire('install')).rejects.toThrow('no room');

    expect([...stores.keys()]).toEqual([]);
  });

  it.each([
    ['a file cannot be fetched', () => (network = noSignal)],
    ['the files cannot be stored', () => (failPut = true)],
  ])('leaves a cache that was already there when %s', async (_, spoil) => {
    keep();
    spoil();

    await expect(fire('install')).rejects.toThrow();

    expect(stores.get(CACHE)!.size).toBe(FILES.length);
  });
});

describe('activate', () => {
  it('deletes the caches of other versions and nothing else', async () => {
    keep();
    keep('peck-keep-older');
    keep('somebody-else');

    await fire('activate');

    expect([...stores.keys()]).toEqual([CACHE, 'somebody-else']);
  });
});

/** A message from a page, as the worker is handed it. */
const tell = (data: unknown) => listeners.get('message')!({ data });

describe('taking over', () => {
  it('does not happen on install, activate or any read', async () => {
    await fire('install');
    await fire('activate');
    await load().answer;
    await request(SCRIPT).answer;
    await request('/api/me').answer;

    expect(tookOver).toBe(0);
  });

  it('happens when a page asks, and only then', () => {
    tell({ type: 'peck:take-over' });

    expect(tookOver).toBe(1);
  });

  it.each([
    ['another type', { type: 'peck:other' }],
    ['no type', {}],
    ['a string', 'peck:take-over'],
    ['nothing', undefined],
    ['null', null],
  ])('does not happen for %s', (_, data) => {
    tell(data);

    expect(tookOver).toBe(0);
  });
});

describe('a page load', () => {
  beforeEach(() => keep());

  it.each(['/peck/', '/peck/lists/FERN', '/peck/index.html', '/peck/lists/FERN?from=home'])(
    'of %s asks Hatch first',
    async (path) => {
      const read = load(path);

      expect(await (await read.answer!).text()).toMatch(/^served /);
      await read.settled();
      expect(unregistered).toBe(0);
    },
  );

  it('gets the kept page with no signal', async () => {
    network = noSignal;

    const read = load('/peck/lists/FERN');

    expect(await (await read.answer!).text()).toBe(`kept ${PAGE}`);
    await read.settled();
    expect(unregistered).toBe(0);
    expect(stores.has(CACHE)).toBe(true);
  });

  it('fails as it would have with no signal and nothing kept', async () => {
    stores.clear();
    network = noSignal;

    await expect(load().answer).rejects.toThrow('Failed to fetch');
    expect([...stores.keys()]).toEqual([]);
  });

  it.each([200, 404, 502])('gets the kept page for a %i that is not from Hatch', async (status) => {
    network = () => fromElsewhere('not Hatch', status);

    const read = load();

    expect(await (await read.answer!).text()).toBe(`kept ${PAGE}`);
    await read.settled();
    expect(unregistered).toBe(0);
    expect(stores.has(CACHE)).toBe(true);
  });

  it('gets what came where it is not from Hatch and nothing is kept', async () => {
    stores.clear();
    network = () => fromElsewhere('not Hatch', 502);

    expect((await load().answer!).status).toBe(502);
  });

  it.each([401, 503])('gets Hatch’s own %i and keeps the files', async (status) => {
    network = () => fromHatch('', status);

    const read = load();

    expect((await read.answer!).status).toBe(status);
    await read.settled();
    expect(unregistered).toBe(0);
    expect(stores.has(CACHE)).toBe(true);
  });

  it('gets Hatch’s 404, and takes the worker and every cache of Peck’s with it', async () => {
    keep('peck-keep-older');
    keep('somebody-else');
    network = () => fromHatch('', 404);

    const read = load();

    expect((await read.answer!).status).toBe(404);
    await read.settled();
    expect(unregistered).toBe(1);
    expect([...stores.keys()]).toEqual(['somebody-else']);
  });
});

describe('a redirected page load', () => {
  beforeEach(() => keep());

  /** Redirects the page load, and answers the read that follows it with `probe`. */
  function redirected(probe: () => Response | Promise<Response>) {
    const redirect = hiddenRedirect();
    network = (_, init) => (init ? probe() : redirect);
    return { redirect, read: load('/peck/lists/FERN') };
  }

  it('is handed back untouched, and Hatch is asked for the page in a way that can be read', async () => {
    const { redirect, read } = redirected(() => fromHatch('', 401));

    expect(await read.answer).toBe(redirect);
    await read.settled();
    expect(asked[1]).toEqual({ path: PAGE, init: { cache: 'no-store', redirect: 'manual' } });
  });

  it('takes Peck off where that read is Hatch’s 404', async () => {
    const { read } = redirected(() => fromHatch('', 404));

    await read.settled();

    expect(unregistered).toBe(1);
    expect([...stores.keys()]).toEqual([]);
  });

  it.each([
    ['a 401', () => fromHatch('', 401)],
    ['a 200', () => fromHatch('the page')],
    ['a 404 that is not from Hatch', () => fromElsewhere('', 404)],
    ['no answer', noSignal],
  ])('keeps Peck where that read is %s', async (_, probe) => {
    const { read } = redirected(probe);

    await read.settled();

    expect(unregistered).toBe(0);
    expect(stores.has(CACHE)).toBe(true);
  });
});

describe('a file', () => {
  beforeEach(() => keep());

  it('in the list comes from the cache, whatever its query', async () => {
    const read = request(`${SCRIPT}?v=2`);

    expect(await (await read.answer!).text()).toBe(`kept ${SCRIPT}`);
    expect(asked).toEqual([]);
  });

  it('in the list is read from this version’s cache alone, and from Hatch if it is not there', async () => {
    stores.clear();
    keep('peck-keep-older');

    const read = request(SCRIPT);

    expect(await (await read.answer!).text()).toBe(`served ${SCRIPT}`);
    expect([...stores.keys()]).toEqual(['peck-keep-older']);
  });

  it('in the list that is opened by its address comes from the cache too', async () => {
    const read = load(SCRIPT);

    expect(await (await read.answer!).text()).toBe(`kept ${SCRIPT}`);
  });

  it.each([
    ['not in the list', '/peck/assets/other.js', {}],
    ['not in the list and opened by its address', '/peck/sw.js', { mode: 'navigate' }],
    ['a read under Peck that loads no page', '/peck/lists/FERN', {}],
    ['under the API', '/api/me', {}],
    ['a load of the API', '/api/issues', { mode: 'navigate' }],
    ['a POST', SCRIPT, { method: 'POST' }],
    ['a posted page load', '/peck/', { method: 'POST', mode: 'navigate' }],
    ['on another origin', `https://elsewhere.test${SCRIPT}`, {}],
    ['the board', '/', { mode: 'navigate' }],
    ['the sign-in shell', '/auth/', { mode: 'navigate' }],
    ['beside the scope', '/peck', { mode: 'navigate' }],
  ])('%s is left to the browser', (_, path, how) => {
    expect(request(path, how).answer).toBeUndefined();
    expect(asked).toEqual([]);
  });
});
