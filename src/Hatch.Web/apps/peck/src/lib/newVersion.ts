import { isBusy } from './busy';
import { mayTakeOver, type Moment } from './quiet';

/** What the worker is told, and the only thing it acts on (worker/sw.js). */
export const TAKE_OVER = 'peck:take-over';

/**
 * How long opening Peck waits for a version to take over before it draws
 * anyway. Chromium takes about a second to activate a version after it is told
 * to, so this is well past that, and still short enough that a worker which
 * never answers (an old one has no listener for this) costs one wait.
 */
export const OPEN_WAIT_MS = 3000;

/**
 * How long the first ask to a waiting version holds off, counted out of
 * OPEN_WAIT_MS rather than on top of it. Asked the instant the opening
 * navigation starts, Chromium never finishes activating the waiting worker -
 * no retry and no amount of waiting afterwards recovers it - so the first ask
 * has to land after the navigation has had room to settle, not before.
 */
export const OPEN_SETTLE_MS = 500;

/** A real wait, used unless a test says otherwise. */
const realWait = (ms: number) => new Promise<void>((resolve) => setTimeout(resolve, ms));

/** The part of a worker this needs, so a test can stand in for it. */
export type VersionWorker = Pick<ServiceWorker, 'state' | 'postMessage' | 'addEventListener'>;

/** The part of a registration this needs. */
export type VersionRegistration = Pick<ServiceWorkerRegistration, 'update' | 'addEventListener'> & {
  waiting: VersionWorker | null;
  installing: VersionWorker | null;
};

/** What a page gives to checking for a new version and taking it over. */
export interface VersionPage {
  registration: VersionRegistration;
  document: Pick<Document, 'visibilityState' | 'addEventListener'>;
  window: Pick<Window, 'addEventListener'>;
  /** Reloads at the same address. */
  reload: () => void;
  /** Whether anything is in use. Peck's own, unless a test says otherwise. */
  busy?: () => boolean;
}

/** The workers that have been asked, so nothing asks twice or reloads twice. */
const asked = new WeakSet<VersionWorker>();

/**
 * Asks a waiting version to take over, and reloads once it has: its files are
 * the only ones left by then, so staying would be a page of half of each.
 * Resolves when the version has taken over (after the reload is called), and
 * never if it does not. Asking the same worker again does nothing.
 */
export function takeOver(waiting: VersionWorker, reload: () => void): Promise<void> {
  return new Promise((resolve) => {
    if (asked.has(waiting)) return;
    asked.add(waiting);

    const done = () => {
      if (waiting.state !== 'activated') return;
      reload();
      resolve();
    };
    waiting.addEventListener('statechange', done);
    waiting.postMessage({ type: TAKE_OVER });
    // It may have got there between the message and the listener.
    done();
  });
}

/**
 * Checks for a new version when Peck is opened, comes back to the front, and
 * gets signal again; and takes a waiting one over when Peck goes to the
 * background with nothing busy. A check that fails changes nothing.
 */
export function watchForNewVersion(page: VersionPage): void {
  const { registration, document, reload } = page;
  const busy = page.busy ?? isBusy;
  let checking = false;

  /** One check at a time, and an error says nothing about the version in use. */
  const check = async () => {
    if (checking) return;
    checking = true;
    try {
      await registration.update();
    } catch {
      // No signal, or a download that stopped part-way: the version in use
      // keeps working and the next check tries again.
    } finally {
      checking = false;
    }
  };

  const moment = (): Moment => (document.visibilityState === 'hidden' ? 'hidden' : 'visible');

  /** Takes over the waiting version if it is quiet. */
  const settle = () => {
    const { waiting } = registration;
    if (waiting && mayTakeOver({ moment: moment(), busy: busy() })) void takeOver(waiting, reload);
  };

  document.addEventListener('visibilitychange', () => {
    if (document.visibilityState === 'visible') void check();
    else settle();
  });
  page.window.addEventListener('online', () => void check());

  // A download that finishes while Peck is in the background is a quiet moment.
  const watching = new WeakSet<VersionWorker>();
  const watch = (worker: VersionWorker | null) => {
    if (!worker || watching.has(worker)) return;
    watching.add(worker);
    worker.addEventListener('statechange', () => {
      if (worker.state === 'installed') settle();
    });
  };
  registration.addEventListener('updatefound', () => watch(registration.installing));
  watch(registration.installing);

  settle();
  void check();
}

/** What a page needs to take a waiting version over before it draws. */
export interface OpenPage {
  production: boolean;
  /** Where Peck is served, with its trailing slash. */
  base: string;
  workers: { getRegistration(scope: string): Promise<{ waiting: VersionWorker | null } | undefined> } | undefined;
  reload: () => void;
  /** Resolves after `ms`. */
  wait?: (ms: number) => Promise<void>;
  /** Resolves after `ms`, before the first ask to a waiting version. */
  settle?: (ms: number) => Promise<void>;
}

/**
 * Opening Peck is a quiet moment: nothing is drawn yet. A version already
 * waiting takes over before the first screen, and 'reloading' says to draw
 * nothing, since the page is about to be loaded again. Anything else, 'draw':
 * no version waiting, no worker, a worker that does not answer within
 * OPEN_WAIT_MS (an old one has no listener for this), or a failure of any kind.
 * The first ask itself waits out OPEN_SETTLE_MS, so it never lands at the very
 * start of the navigation that is opening Peck (see OPEN_SETTLE_MS).
 */
export async function takeOverAtOpen({
  production,
  base,
  workers,
  reload,
  wait = realWait,
  settle = realWait,
}: OpenPage): Promise<'draw' | 'reloading'> {
  if (!production || !workers) return 'draw';

  const attempt = async (): Promise<'draw' | 'reloading'> => {
    await settle(OPEN_SETTLE_MS);

    const registration = await workers.getRegistration(base);
    const waiting = registration?.waiting;
    if (!waiting || !mayTakeOver({ moment: 'open', busy: false })) return 'draw';

    await takeOver(waiting, reload);
    return 'reloading';
  };

  return Promise.race([attempt().catch((): 'draw' => 'draw'), wait(OPEN_WAIT_MS).then((): 'draw' => 'draw')]);
}
