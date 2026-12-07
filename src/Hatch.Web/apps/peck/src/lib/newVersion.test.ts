import { describe, expect, it, vi } from 'vitest';
import {
  OPEN_SETTLE_MS,
  OPEN_WAIT_MS,
  TAKE_OVER,
  takeOverAtOpen,
  watchForNewVersion,
  type VersionPage,
  type VersionRegistration,
  type VersionWorker,
} from './newVersion';

/** A worker that keeps what it was sent, and can be moved on a state. */
function worker(state: ServiceWorkerState = 'installed') {
  const listeners: (() => void)[] = [];
  const stand = {
    state,
    sent: [] as unknown[],
    postMessage: (message: unknown) => {
      stand.sent.push(message);
    },
    addEventListener: (type: string, listener: () => void) => {
      if (type === 'statechange') listeners.push(listener);
    },
    move(to: ServiceWorkerState) {
      stand.state = to;
      listeners.forEach((listener) => listener());
    },
  };
  return stand;
}
type Worker = ReturnType<typeof worker>;

/** A page with a registration, and the ways to change what it sees. */
function setup({ waiting = null as Worker | null, visibility = 'visible', busy = false } = {}) {
  const documentListeners: (() => void)[] = [];
  const windowListeners = new Map<string, () => void>();
  const registrationListeners: (() => void)[] = [];
  const check = { update: vi.fn(() => Promise.resolve()) };

  const registration = {
    waiting: waiting as VersionWorker | null,
    installing: null as VersionWorker | null,
    update: () => check.update(),
    addEventListener: (type: string, listener: () => void) => {
      if (type === 'updatefound') registrationListeners.push(listener);
    },
  };
  const doc = {
    visibilityState: visibility as DocumentVisibilityState,
    addEventListener: (type: string, listener: () => void) => {
      if (type === 'visibilitychange') documentListeners.push(listener);
    },
  };
  const state = { busy };
  const reload = vi.fn();

  const page = {
    registration: registration as unknown as VersionRegistration,
    document: doc,
    window: {
      addEventListener: (type: string, listener: () => void) => windowListeners.set(type, listener),
    },
    reload,
    busy: () => state.busy,
  } as unknown as VersionPage;

  return {
    reload,
    state,
    check,
    start: () => watchForNewVersion(page),
    go(visibility: DocumentVisibilityState) {
      doc.visibilityState = visibility;
      documentListeners.forEach((listener) => listener());
    },
    online: () => windowListeners.get('online')!(),
    /** A download finishing: the worker is installed and waiting. */
    download(next: Worker) {
      registration.installing = next as unknown as VersionWorker;
      registrationListeners.forEach((listener) => listener());
      registration.waiting = next as unknown as VersionWorker;
      next.move('installed');
    },
  };
}

const flush = () => new Promise((resolve) => setTimeout(resolve, 0));

describe('checking for a new version', () => {
  it('happens once on open', async () => {
    const page = setup();

    page.start();
    await flush();

    expect(page.check.update).toHaveBeenCalledTimes(1);
  });

  it('happens when Peck comes back to the front, and not when it goes away', async () => {
    const page = setup({ visibility: 'hidden' });
    page.start();
    await flush();

    page.go('visible');
    await flush();
    page.go('hidden');
    await flush();

    expect(page.check.update).toHaveBeenCalledTimes(2);
  });

  it('happens when signal returns', async () => {
    const page = setup();
    page.start();
    await flush();

    page.online();
    await flush();

    expect(page.check.update).toHaveBeenCalledTimes(2);
  });

  it('is one at a time', async () => {
    const page = setup();
    let finish!: () => void;
    page.check.update = vi.fn(() => new Promise<void>((resolve) => (finish = resolve)));
    page.start();

    page.online();
    page.go('hidden');
    page.go('visible');
    expect(page.check.update).toHaveBeenCalledTimes(1);

    finish();
    await flush();
    page.online();

    expect(page.check.update).toHaveBeenCalledTimes(2);
  });

  it('that fails changes nothing, and the next one tries again', async () => {
    const waiting = worker();
    const page = setup({ waiting, visibility: 'visible' });
    page.check.update = vi.fn(() => Promise.reject(new Error('no signal')));

    page.start();
    await flush();
    page.online();
    await flush();

    expect(page.check.update).toHaveBeenCalledTimes(2);
    expect(waiting.sent).toEqual([]);
    expect(page.reload).not.toHaveBeenCalled();
  });
});

describe('taking over', () => {
  it('asks the waiting version when Peck goes to the background and nothing is busy', () => {
    const waiting = worker();
    const page = setup({ waiting });
    page.start();

    page.go('hidden');

    expect(waiting.sent).toEqual([{ type: TAKE_OVER }]);
  });

  it('reloads when that version has taken over, and not before', () => {
    const waiting = worker();
    const page = setup({ waiting });
    page.start();
    page.go('hidden');

    waiting.move('activating');
    expect(page.reload).not.toHaveBeenCalled();

    waiting.move('activated');
    expect(page.reload).toHaveBeenCalledTimes(1);
  });

  it('reloads even where Peck has come to the front meanwhile', () => {
    const waiting = worker();
    const page = setup({ waiting });
    page.start();
    page.go('hidden');
    page.go('visible');

    waiting.move('activated');

    expect(page.reload).toHaveBeenCalledTimes(1);
  });

  it('asks nothing of a busy Peck in the background', () => {
    const waiting = worker();
    const page = setup({ waiting, busy: true });
    page.start();

    page.go('hidden');

    expect(waiting.sent).toEqual([]);
  });

  it('asks when the busy thing is done and Peck goes away again', () => {
    const waiting = worker();
    const page = setup({ waiting, busy: true });
    page.start();
    page.go('hidden');
    page.state.busy = false;
    page.go('visible');
    page.go('hidden');

    expect(waiting.sent).toEqual([{ type: TAKE_OVER }]);
  });

  it('asks nothing while Peck is in front, busy or not', () => {
    const waiting = worker();
    const page = setup({ waiting });
    page.start();

    page.go('visible');
    page.state.busy = true;
    page.go('visible');

    expect(waiting.sent).toEqual([]);
  });

  it('asks nothing in the background where nothing is waiting', () => {
    const page = setup();
    page.start();

    expect(() => page.go('hidden')).not.toThrow();
  });

  it('asks a version that finishes downloading in the background', () => {
    const page = setup({ visibility: 'hidden' });
    page.start();
    const next = worker('installing');

    page.download(next);

    expect(next.sent).toEqual([{ type: TAKE_OVER }]);
  });

  it('does not ask a version that finishes downloading while Peck is in front', () => {
    const page = setup({ visibility: 'visible' });
    page.start();
    const next = worker('installing');

    page.download(next);

    expect(next.sent).toEqual([]);
    expect(page.reload).not.toHaveBeenCalled();
  });

  it('does not ask a version that finishes downloading while Peck is busy in the background', () => {
    const page = setup({ visibility: 'hidden', busy: true });
    page.start();
    const next = worker('installing');

    page.download(next);

    expect(next.sent).toEqual([]);
  });

  it('asks one version once, and reloads once', () => {
    const waiting = worker();
    const page = setup({ waiting });
    page.start();

    page.go('hidden');
    page.go('visible');
    page.go('hidden');
    waiting.move('activated');

    expect(waiting.sent).toHaveLength(1);
    expect(page.reload).toHaveBeenCalledTimes(1);
  });

  it('asks at once, in the background, of a version waiting from before', () => {
    const waiting = worker();
    const page = setup({ waiting, visibility: 'hidden' });

    page.start();

    expect(waiting.sent).toEqual([{ type: TAKE_OVER }]);
  });
});

describe('taking over at open', () => {
  type Read = (scope: string) => Promise<{ waiting: VersionWorker | null } | undefined>;
  const never = () => new Promise<void>(() => {});
  const opened = (waiting: Worker | null, extra = {}) => {
    const reload = vi.fn();
    const getRegistration = vi.fn<Read>(() => Promise.resolve({ waiting: waiting as VersionWorker | null }));
    return {
      reload,
      getRegistration,
      page: {
        production: true,
        base: '/peck/',
        workers: { getRegistration },
        reload,
        wait: never,
        settle: () => Promise.resolve(),
        ...extra,
      },
    };
  };

  it('asks a waiting version once, draws nothing until it has taken over, then reloads', async () => {
    const waiting = worker();
    const { page, reload, getRegistration } = opened(waiting);
    let result: string | undefined;

    void takeOverAtOpen(page).then((value) => (result = value));
    await flush();

    expect(getRegistration).toHaveBeenCalledWith('/peck/');
    expect(waiting.sent).toEqual([{ type: TAKE_OVER }]);
    expect(result).toBeUndefined();
    expect(reload).not.toHaveBeenCalled();

    waiting.move('activated');
    await flush();

    expect(reload).toHaveBeenCalledTimes(1);
    expect(result).toBe('reloading');
  });

  it('never asks before the opening navigation has had room to settle', async () => {
    vi.useFakeTimers();
    try {
      const waiting = worker();
      const { page, getRegistration } = opened(waiting, { settle: undefined });

      void takeOverAtOpen(page);
      await vi.advanceTimersByTimeAsync(OPEN_SETTLE_MS - 1);
      expect(getRegistration).not.toHaveBeenCalled();
      expect(waiting.sent).toEqual([]);

      await vi.advanceTimersByTimeAsync(1);
      expect(waiting.sent).toEqual([{ type: TAKE_OVER }]);
    } finally {
      vi.useRealTimers();
    }
  });

  it('draws at once where nothing is waiting', async () => {
    const { page, reload } = opened(null);

    await expect(takeOverAtOpen(page)).resolves.toBe('draw');
    expect(reload).not.toHaveBeenCalled();
  });

  it('draws at once where Peck has no registration yet', async () => {
    const { page } = opened(null);
    page.workers.getRegistration.mockResolvedValue(undefined);

    await expect(takeOverAtOpen(page)).resolves.toBe('draw');
  });

  it('draws where the version does not take over within a second', async () => {
    vi.useFakeTimers();
    try {
      const waiting = worker();
      const { page, reload } = opened(waiting, {
        wait: (ms: number) => new Promise<void>((resolve) => setTimeout(resolve, ms)),
      });
      let result: string | undefined;

      void takeOverAtOpen(page).then((value) => (result = value));
      await vi.advanceTimersByTimeAsync(OPEN_WAIT_MS - 1);
      expect(result).toBeUndefined();

      await vi.advanceTimersByTimeAsync(1);

      expect(result).toBe('draw');
      expect(reload).not.toHaveBeenCalled();
    } finally {
      vi.useRealTimers();
    }
  });

  it('draws where the registration cannot be read', async () => {
    const { page } = opened(null);
    page.workers.getRegistration.mockRejectedValue(new Error('no'));

    await expect(takeOverAtOpen(page)).resolves.toBe('draw');
  });

  it.each([
    ['in development', { production: false }],
    ['in a browser with no workers', { workers: undefined }],
  ])('draws at once %s', async (_, how) => {
    const { page, getRegistration } = opened(worker(), how);

    await expect(takeOverAtOpen(page)).resolves.toBe('draw');
    expect(getRegistration).not.toHaveBeenCalled();
  });
});
