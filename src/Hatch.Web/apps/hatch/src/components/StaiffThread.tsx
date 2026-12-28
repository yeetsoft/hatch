import { useState } from 'react';
import { Link } from 'react-router-dom';
import { Button, Field } from '@hatch/ui';
import { deleteStaiffThread, patchStaiffThread } from '../api/client';
import { message } from '../lib/errors';
import {
  correctedWords,
  deleteThreadQuestion,
  lookAtWords,
  threadDraft,
  threadPatch,
  threadSaveable,
  threadSubject,
} from '../lib/staiff';
import type { ThreadDraft } from '../lib/staiff';
import type { PartThread } from '../types';

/**
 * One thread of the notebook. An open one has Edit and Delete beside it; a closed
 * one has neither, since the part closed it and the server refuses a correction
 * to it. Edit opens the three fields in place.
 *
 * What the thread says is drawn as text. A refusal is the server's sentence,
 * shown on the row as it came; success asks the page to read again.
 */
export function StaiffThread({ thread, now, reload }: { thread: PartThread; now: Date; reload: () => void }) {
  const [draft, setDraft] = useState<ThreadDraft | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const corrected = correctedWords(thread);
  const open = thread.closedAt === null;

  async function save() {
    if (!draft) return;
    const patch = threadPatch(thread, draft);
    if (patch === null) {
      setDraft(null);
      return;
    }
    setBusy(true);
    setError(null);
    try {
      await patchStaiffThread(thread.id, patch);
      setDraft(null);
      reload();
    } catch (err) {
      setError(message(err));
    } finally {
      setBusy(false);
    }
  }

  async function remove() {
    if (!confirm(deleteThreadQuestion(thread))) return;
    setBusy(true);
    setError(null);
    try {
      await deleteStaiffThread(thread.id);
      reload();
    } catch (err) {
      setError(message(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="hatch-staiff-bar">
      <div className="hatch-staiff-action">
        <span className="hatch-staiff-title">
          {thread.ticket ? <Link to={`/issues/${thread.ticket}`}>{thread.ticket}</Link> : threadSubject(thread)}
        </span>
        {draft ? (
          <div className="hatch-staiff-edit">
            <Field label="Watching">
              <input value={draft.watching} onChange={(e) => setDraft({ ...draft, watching: e.target.value })} />
            </Field>
            <Field label="Expects">
              <input value={draft.expects} onChange={(e) => setDraft({ ...draft, expects: e.target.value })} />
            </Field>
            <Field label="Looks again at">
              <input
                type="datetime-local"
                value={draft.lookAt}
                onChange={(e) => setDraft({ ...draft, lookAt: e.target.value })}
              />
            </Field>
            <div className="hatch-form-actions">
              <Button variant="primary" loading={busy} disabled={busy || !threadSaveable(draft)} onClick={() => void save()}>
                Save
              </Button>
              <Button
                disabled={busy}
                onClick={() => {
                  setDraft(null);
                  setError(null);
                }}
              >
                Cancel
              </Button>
            </div>
          </div>
        ) : (
          <>
            <span className="hatch-staiff-meta">Watching: {thread.watching}</span>
            <span className="hatch-staiff-meta">Expects: {thread.expects}</span>
            <span className="hatch-staiff-meta">
              {lookAtWords(thread.lookAt, now)}
              {corrected ? ` · ${corrected}` : ''}
            </span>
          </>
        )}
        {error && (
          <p className="hatch-staiff-state text-danger" role="alert">
            {error}
          </p>
        )}
      </div>
      {open && !draft && (
        <span className="hatch-staiff-actions">
          <Button disabled={busy} onClick={() => setDraft(threadDraft(thread))}>
            Edit
          </Button>
          <Button variant="danger" disabled={busy} onClick={() => void remove()}>
            Delete
          </Button>
        </span>
      )}
    </div>
  );
}
