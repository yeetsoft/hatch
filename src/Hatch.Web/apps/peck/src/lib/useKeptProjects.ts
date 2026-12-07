import { useEffect, useState, useSyncExternalStore } from 'react';
import { keep, type KeptProject } from '../keep';

/**
 * The board projects the person may file a ticket into, as the phone last read them, read again each time
 * `keep` moves (as `useShownList` does). `undefined` while the first read is out; an empty list where the phone
 * has none kept, which is also what a read that found nothing leaves, so both mean "none kept".
 */
export function useKeptProjects(): KeptProject[] | undefined {
  const version = useSyncExternalStore(keep.subscribe, keep.version, keep.version);
  const [projects, setProjects] = useState<KeptProject[] | undefined>(undefined);

  useEffect(() => {
    let live = true;
    void keep.projects().then((found) => {
      if (live) setProjects(found ?? []);
    });
    return () => {
      live = false;
    };
  }, [version]);

  return projects;
}
