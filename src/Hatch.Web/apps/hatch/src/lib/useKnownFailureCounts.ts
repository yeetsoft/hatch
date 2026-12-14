import { useCallback, useEffect, useState } from 'react';
import { getKnownFailures } from '../api/client';
import type { Project } from '../types';

/**
 * How many active known failures each project holds, by project id.
 *
 * `ProjectDto` carries no count, so this reads each project's active list
 * itself: one small read per project once the projects are known. A failed read
 * leaves that project out of the map, which the row draws as a dash, and never
 * fails the page. `refresh` reads them all again, as the dialog's `onChanged`
 * asks after a retire or a record.
 */
export function useKnownFailureCounts(projects: Project[] | null) {
  const [counts, setCounts] = useState<Map<number, number>>(() => new Map());
  const [round, setRound] = useState(0);

  const refresh = useCallback(() => setRound((n) => n + 1), []);

  useEffect(() => {
    if (projects === null) return;

    let alive = true;
    for (const { id } of projects) {
      getKnownFailures(id)
        .then((failures) => {
          if (!alive) return;
          setCounts((prev) => new Map(prev).set(id, failures.length));
        })
        .catch(() => {
          if (!alive) return;
          setCounts((prev) => {
            if (!prev.has(id)) return prev;
            const next = new Map(prev);
            next.delete(id);
            return next;
          });
        });
    }

    return () => {
      alive = false;
    };
  }, [projects, round]);

  return { counts, refresh };
}
