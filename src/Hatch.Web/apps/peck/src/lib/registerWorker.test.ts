import { describe, expect, it, vi } from 'vitest';
import { registerWorker } from './registerWorker';

/** A page that has not finished loading, and the way to finish it. */
function page() {
  const waiting: (() => void)[] = [];
  return {
    addEventListener: (type: string, listener: unknown) => {
      if (type === 'load') waiting.push(listener as () => void);
    },
    load: () => waiting.forEach((listener) => listener()),
  };
}

const workers = (register = vi.fn(() => Promise.resolve({} as ServiceWorkerRegistration))) => ({ register });

describe('registering Peck’s worker', () => {
  it('registers nothing in development', () => {
    const container = workers();
    const window = page();

    registerWorker({ production: false, base: '/peck/', workers: container, page: window });
    window.load();

    expect(container.register).not.toHaveBeenCalled();
  });

  it('registers /peck/sw.js for /peck/ alone, once the page has loaded', () => {
    const container = workers();
    const window = page();

    registerWorker({ production: true, base: '/peck/', workers: container, page: window });
    expect(container.register).not.toHaveBeenCalled();
    window.load();

    expect(container.register).toHaveBeenCalledExactlyOnceWith('/peck/sw.js', { scope: '/peck/' });
  });

  it('does without in a browser that has no workers', () => {
    const window = page();

    expect(() => {
      registerWorker({ production: true, base: '/peck/', workers: undefined, page: window });
      window.load();
    }).not.toThrow();
  });

  it('swallows a refused registration', async () => {
    const refused = Promise.reject<ServiceWorkerRegistration>(new Error('insecure'));
    const caught = vi.spyOn(refused, 'catch');
    const window = page();

    registerWorker({ production: true, base: '/peck/', workers: workers(vi.fn(() => refused)), page: window });
    window.load();

    expect(caught).toHaveBeenCalled();
    await expect(caught.mock.results[0].value).resolves.toBeUndefined();
  });
});
