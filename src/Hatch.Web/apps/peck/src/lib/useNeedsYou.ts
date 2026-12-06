import { useEffect, useState, useSyncExternalStore } from 'react';
import { keep } from '../keep';
import type { ClashField } from '../keep/changes';
import { fieldsNeedingYou } from './needsYou';

const NONE: ReadonlySet<ClashField> = new Set();

/**
 * The fields of one todo with a clash waiting, read again whenever the phone's
 * copy or queue moves. `names` are what the todo goes by: its key, and the id
 * of its `make` where it was made here.
 */
export function useNeedsYou(names: readonly string[]): ReadonlySet<ClashField> {
  const version = useSyncExternalStore(keep.subscribe, keep.version, () => 0);
  const [fields, setFields] = useState<ReadonlySet<ClashField>>(NONE);
  const named = names.join('\n');

  useEffect(() => {
    let live = true;
    void keep
      .readAside()
      .then((aside) => {
        if (live) setFields(fieldsNeedingYou(aside, named.split('\n')));
      })
      .catch(() => {
        // The phone's own storage failing is HA-3061's to tell.
      });
    return () => {
      live = false;
    };
  }, [version, named]);

  return fields;
}
