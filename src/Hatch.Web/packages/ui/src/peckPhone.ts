/**
 * What Peck keeps on a phone, as the board needs to know it.
 *
 * Peck and the board are served from one origin, so they share one IndexedDB.
 * Signing out of the board has to empty Peck's database, and has to ask first
 * when that database holds changes Hatch has not been sent. This file is the one
 * place that names the database and reaches into it from outside Peck, so both
 * apps agree on the name without the board importing any of Peck.
 *
 * The factory is passed in so a test can hand it `fake-indexeddb`; the board
 * passes the global `indexedDB`. Import this by its subpath, never the barrel.
 */

/** The name Peck's database is opened under. */
export const PECK_DB_NAME = 'peck';

/** The stores whose rows are changes Hatch has not been sent: the queue, and what was set aside. */
const UNSENT_STORES = ['changes', 'aside'] as const;

/**
 * How many changes Peck holds that have not been sent to Hatch: the queue and
 * the changes set aside, together.
 *
 * It never creates the database - a phone that never ran Peck answers 0 and is
 * left without one - and answers 0 on any error, since a count that cannot be
 * read must not stand between a person and signing out.
 */
export function unsentOnPhone(factory: IDBFactory): Promise<number> {
  return new Promise((resolve) => {
    let request: IDBOpenDBRequest;
    try {
      // No version: opens whatever is there, and upgrades nothing.
      request = factory.open(PECK_DB_NAME);
    } catch {
      resolve(0);
      return;
    }

    request.onupgradeneeded = () => {
      // There was no database. Abort, so the half-made one is discarded.
      try {
        request.transaction?.abort();
      } catch {
        // Already finished; the error handler answers.
      }
      resolve(0);
    };
    request.onerror = () => resolve(0);
    request.onblocked = () => {};
    request.onsuccess = () => {
      const db = request.result;
      try {
        // An older Peck has `changes` and no `aside`: count what exists.
        const present = UNSENT_STORES.filter((name) => db.objectStoreNames.contains(name));
        if (present.length === 0) {
          db.close();
          resolve(0);
          return;
        }
        const transaction = db.transaction(present, 'readonly');
        const counts = present.map((name) => transaction.objectStore(name).count());
        const done = (total: number) => {
          // Closed before answering: this connection would block the delete that follows.
          db.close();
          resolve(total);
        };
        transaction.oncomplete = () => done(counts.reduce((sum, count) => sum + (count.result as number), 0));
        transaction.onerror = () => done(0);
        transaction.onabort = () => done(0);
      } catch {
        db.close();
        resolve(0);
      }
    };
  });
}

/**
 * Deletes Peck's database from this phone.
 *
 * Resolves when it is gone, and also when the delete is `blocked`: a window of
 * Peck still holding a connection closes it on `versionchange`, so the delete
 * completes on its own once that window answers. Rejects only on an error.
 */
export function clearPeckDatabase(factory: IDBFactory): Promise<void> {
  return new Promise((resolve, reject) => {
    const request = factory.deleteDatabase(PECK_DB_NAME);
    request.onsuccess = () => resolve();
    request.onblocked = () => resolve();
    request.onerror = () => reject(request.error ?? new Error('IndexedDB would not delete the database'));
  });
}
