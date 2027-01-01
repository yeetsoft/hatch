/* The split dialog, bound to React.

   Everything it decides is in lib/splitSession.ts, which has no React in it so
   a test can drive it. This hook makes one session for the page, redraws when
   it changes, and keeps `reload` and the confirmation current without making a
   new session when they do - as useRemand does for the remand dialog. */

import { useEffect, useState, useSyncExternalStore } from 'react';
import { getIssueQuestions, getSplitPlan, postSplit, putSplitRequest } from '../api/client';
import { createSplitSession } from './splitSession';
import type { SplitSession, SplitView } from './splitSession';
import type { Issue, SplitResult } from '../types';

export interface Split extends SplitSession {
  state: SplitView;
}

/**
 * @param reload How the page catches up with what the split did.
 * @param onSplit Told once the split has gone through and the page has read
 * again - the confirmation in the corner is raised from it.
 * @param onAsked The same, once a ticket has been marked for a session to split.
 */
export function useSplit(
  reload: () => Promise<void>,
  onSplit?: (result: SplitResult) => void,
  onAsked?: (issue: Issue) => void,
): Split {
  // One store for the life of the page: the session, and who is listening.
  const [store] = useState(() => {
    const listeners = new Set<() => void>();
    const session = createSplitSession({
      reads: { getSplitPlan, getIssueQuestions, postSplit, putSplitRequest },
      onChange: () => listeners.forEach((listener) => listener()),
      reload,
      onSplit,
      onAsked,
    });
    return { session, listeners };
  });

  // The latest `reload`, `onSplit` and `onAsked`, swapped in without making a new session.
  useEffect(() => {
    store.session.handle({ reload, onSplit, onAsked });
  });

  const state = useSyncExternalStore(
    (listener) => {
      store.listeners.add(listener);
      return () => void store.listeners.delete(listener);
    },
    store.session.view,
  );

  return { ...store.session, state };
}
