import { Button, Field, Modal } from '@hatch/ui';
import { peckTodoHref } from '../lib/linkedTodos';
import type { PullIn } from '../lib/usePullIn';

/**
 * Pulling a board issue into a list, as a todo: the one part of HA-2998 the
 * board does and Peck does not, since the board has no queue of its own. The
 * todo is linked to the issue at birth, but the issue is only read - nothing
 * is written on it.
 *
 * Add sends `filedFromKey`, the issue's own key, and the dialog stays open to
 * say where the todo landed, with a link to it in Peck. A caller in no list
 * is told so before any list or title is drawn, with a link to Peck instead.
 *
 * Presentational, like RemandDialog: the lists, the request, the busy flag
 * and the server's refusal are lib/usePullIn.ts's.
 */
export function PullInDialog({ issueKey, pullIn }: { issueKey: string; pullIn: PullIn }) {
  const { open, lists, listKey, title, busy, error, made, chooseList, setTitle, confirm, close } = pullIn;

  return (
    <Modal open={open} onClose={close} title="Pull in">
      {made ? (
        <p>
          Added. <a href={peckTodoHref(made.listKey, made.todoKey)}>Open it in Peck</a>.
        </p>
      ) : lists && lists.length === 0 ? (
        <p>
          You are in no list, so there is nowhere to pull <code>{issueKey}</code> into. <a href="/peck/">Open Peck</a> to make one.
        </p>
      ) : (
        <div className="hatch-form">
          <Field label="List">
            <select value={listKey} disabled={!lists || busy} onChange={(e) => chooseList(e.target.value)}>
              {(lists ?? []).map((l) => (
                <option key={l.key} value={l.key}>
                  {l.name}
                </option>
              ))}
            </select>
          </Field>

          <Field label="Title">
            <input value={title} disabled={busy} onChange={(e) => setTitle(e.target.value)} />
          </Field>

          {error && <p className="text-danger">{error}</p>}

          <div className="hatch-form-actions">
            <Button onClick={close}>Cancel</Button>
            <Button variant="primary" loading={busy} disabled={!lists || !listKey || !title.trim()} onClick={confirm}>
              Add
            </Button>
          </div>
        </div>
      )}
    </Modal>
  );
}
