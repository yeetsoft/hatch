/* Pull in: a todo made from this issue's page, linked to it at birth.

   Opening the dialog reads the caller's lists, not on every page load but
   only then, since most issue pages are never pulled in from. Add is the
   only call that writes anything - leaving the dialog any other way, the
   same as RemandDialog, sends nothing.

   Takes the issue's key and title as arguments to start(), rather than at
   construction, because IssuePage declares this hook above the guard that
   makes `issue` non-null, the same reason useCloseSubtree and useRemand take
   no issue of their own. */

import { useCallback, useState } from 'react';
import { addTodo, getLists } from '../api/client';
import { message } from './errors';
import type { List } from '../types';

export interface PullIn {
  /** True while the dialog is open. */
  open: boolean;
  /** Null while the lists are loading. */
  lists: List[] | null;
  listKey: string;
  title: string;
  busy: boolean;
  error: string | null;
  /** The todo Add just made, or null until it has. */
  made: { listKey: string; todoKey: string } | null;
  start: (issueKey: string, issueTitle: string) => void;
  chooseList: (listKey: string) => void;
  setTitle: (title: string) => void;
  confirm: () => void;
  close: () => void;
}

export function usePullIn(): PullIn {
  const [open, setOpen] = useState(false);
  const [issueKey, setIssueKey] = useState('');
  const [lists, setLists] = useState<List[] | null>(null);
  const [listKey, setListKey] = useState('');
  const [title, setTitle] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [made, setMade] = useState<{ listKey: string; todoKey: string } | null>(null);

  const start = useCallback((nextIssueKey: string, issueTitle: string) => {
    setOpen(true);
    setIssueKey(nextIssueKey);
    setLists(null);
    setListKey('');
    setTitle(issueTitle);
    setError(null);
    setMade(null);
    void getLists()
      .then((loaded) => {
        setLists(loaded);
        setListKey((current) => current || (loaded[0]?.key ?? ''));
      })
      .catch((err) => setError(message(err)));
  }, []);

  const close = useCallback(() => {
    setOpen(false);
    setBusy(false);
    setError(null);
  }, []);

  const confirm = useCallback(() => {
    if (busy || !listKey) return;

    setBusy(true);
    setError(null);

    void (async () => {
      try {
        const todo = await addTodo(listKey, { title, filedFromKey: issueKey });
        setMade({ listKey, todoKey: todo.key });
      } catch (err) {
        setError(message(err));
      } finally {
        setBusy(false);
      }
    })();
  }, [busy, listKey, title, issueKey]);

  return { open, lists, listKey, title, busy, error, made, start, chooseList: setListKey, setTitle, confirm, close };
}
