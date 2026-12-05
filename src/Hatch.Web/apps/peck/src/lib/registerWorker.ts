/** What registering Peck's worker needs from the page, so a test can stand in for it. */
export interface WorkerPage {
  /** A built Peck. `npm run dev` has no worker to register. */
  production: boolean;
  /** Where Peck is served, with its trailing slash. */
  base: string;
  /** `navigator.serviceWorker`, which a browser may not have. */
  workers: Pick<ServiceWorkerContainer, 'register'> | undefined;
  page: Pick<Window, 'addEventListener'>;
}

/**
 * Registers the worker that keeps Peck's files for opening with no signal
 * (worker/sw.js), scoped to Peck alone. It waits for `load`, so keeping the
 * files never competes with drawing the page. A browser that will not have it
 * runs Peck without it.
 */
export function registerWorker({ production, base, workers, page }: WorkerPage): void {
  if (!production || !workers) return;

  page.addEventListener('load', () => {
    workers.register(`${base}sw.js`, { scope: base }).catch(() => {});
  });
}
