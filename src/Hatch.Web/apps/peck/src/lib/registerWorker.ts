import { watchForNewVersion, type VersionPage } from './newVersion';

/** What registering Peck's worker needs from the page, so a test can stand in for it. */
export interface WorkerPage {
  /** A built Peck. `npm run dev` has no worker to register. */
  production: boolean;
  /** Where Peck is served, with its trailing slash. */
  base: string;
  /** `navigator.serviceWorker`, which a browser may not have. */
  workers: Pick<ServiceWorkerContainer, 'register'> | undefined;
  page: Pick<Window, 'addEventListener'>;
  /**
   * Whether the page has already loaded. Drawing can wait on a new version, so
   * `load` may have fired by the time this runs.
   */
  loaded?: boolean;
  /**
   * What checking for a new version and taking it over needs besides the
   * registration (newVersion.ts). Left out, Peck registers and does no more.
   */
  version?: Pick<VersionPage, 'document' | 'reload' | 'busy'>;
}

/**
 * Registers the worker that keeps Peck's files for opening with no signal
 * (worker/sw.js), scoped to Peck alone. It waits for `load`, so keeping the
 * files never competes with drawing the page. A browser that will not have it
 * runs Peck without it. Once registered, Peck checks for a new version and
 * takes it over at a quiet moment.
 */
export function registerWorker({ production, base, workers, page, loaded = false, version }: WorkerPage): void {
  if (!production || !workers) return;

  const register = () => {
    workers
      .register(`${base}sw.js`, { scope: base })
      .catch(() => undefined)
      .then((registration) => {
        if (registration && version) watchForNewVersion({ ...version, registration, window: page });
      });
  };

  if (loaded) register();
  else page.addEventListener('load', register);
}
