import { useId } from 'react';
import { Button, Modal } from '@hatch/ui';
import { hasTick, isTicked, pressOffSentence, splitHeading, splitPressWord, splitSides, wholeSentence } from '../lib/split';
import { todayUtc } from '../lib/parkedWords';
import type { SplitRow } from '../lib/split';
import type { Split } from '../lib/useSplit';
import type { SplitPlan, SplitTicket } from '../types';

/**
 * What splitting an epic at its blocker will do, drawn from the server's plan
 * before anything is pressed.
 *
 * Every tick and untick asks the server again (lib/splitSession.ts), and the
 * last plan stays drawn while it does, so the lists neither flash nor jump.
 * Nothing is written until the press, and leaving it as it is - the button,
 * escape, the scrim or the cross - sends nothing.
 *
 * Presentational, like RemandDialog: the state and every request are the
 * session's. The presses are in the modal's footer, which keeps them in view
 * on a phone however long the lists are.
 *
 * A ticket with nothing under it may also be given to a session to split. Under
 * no ticket the dialog asks which: park it whole, or have a session split it.
 * Under one, that second press sits below the lists.
 *
 * @param deferred The names of the columns that shelve work. A ticket in one
 * has no tick: a split does not move a ticket out of a column.
 * @param canAsk Whether the reader is a person. Marking a ticket is closed to a
 * key, which is shown the words and no press.
 */
export function SplitDialog({
  split,
  deferred,
  canAsk = false,
}: {
  split: Split;
  deferred: ReadonlySet<string>;
  canAsk?: boolean;
}) {
  const ids = useId();
  const { state } = split;

  // Rendered unconditionally so the modal's own focus, escape and scrim
  // handling is the one that runs - see RemandDialog.
  if (!state.open) return <Modal open={false} onClose={split.close} title="" />;

  const plan = state.plan;
  const heading = splitHeading(state.epic);
  const why = pressOffSentence(state.off);
  const title = state.title ?? plan?.title ?? '';
  const choice = state.choice && plan !== null && plan.key !== null;
  const session = state.leaf && canAsk && !state.marked;
  const sessionOff = state.busy || state.reading || state.words.trim() === '';
  const sessionPress = (
    <div className="hatch-split-choice">
      <Button disabled={sessionOff} onClick={split.askSession}>
        Have a session split it
      </Button>
      <span className="text-muted">What can be built goes on. The next free runner decides the cut and says what it did.</span>
    </div>
  );

  return (
    <Modal
      open
      onClose={split.close}
      title={heading}
      width="wide"
      footer={
        <div className="hatch-form-actions">
          <Button onClick={split.close}>Leave it as it is</Button>
          {/* Where there are two presses, both are in the body, beside what each does. */}
          {!choice && (
            <Button variant="primary" loading={state.busy} disabled={state.off !== null} onClick={split.confirm}>
              {splitPressWord(plan)}
            </Button>
          )}
        </div>
      }
    >
      <div className="hatch-cascade hatch-split">
        {state.opening && (
          <p className="text-muted" role="status" aria-busy="true">
            Reading what would move…
          </p>
        )}

        {state.notice && (
          <p className="hatch-split-notice" role="status">
            {state.notice}
          </p>
        )}

        {plan?.refusal && (
          <p className="text-danger" role="alert">
            {plan.refusal}
          </p>
        )}

        {plan && !state.opening && plan.key !== null && (
          <>
            <label className="hatch-remand-column" htmlFor={`${ids}-question`}>
              <span>{plan.whole && !choice ? 'What is it waiting for? (optional)' : 'What is it waiting for?'}</span>
              <textarea
                id={`${ids}-question`}
                rows={2}
                value={state.words}
                disabled={state.busy}
                onChange={(e) => split.setWords(e.target.value)}
              />
            </label>

            <label className="hatch-remand-column" htmlFor={`${ids}-day`}>
              <span>Look again on</span>
              <input
                id={`${ids}-day`}
                type="date"
                min={todayUtc()}
                value={state.day}
                disabled={state.busy}
                onChange={(e) => split.setDay(e.target.value)}
              />
            </label>

            {choice ? (
              <>
                <p>Is all of it blocked, or only a part?</p>
                <div className="hatch-split-choice">
                  <Button variant="primary" loading={state.busy} disabled={state.off !== null} onClick={split.confirm}>
                    Park it whole
                  </Button>
                  <span className="text-muted">Nothing in it goes on until you lift the pause.</span>
                </div>
                {session && sessionPress}
              </>
            ) : plan.whole ? (
              <p>{wholeSentence(plan.key)}</p>
            ) : (
              <Lists plan={plan} split={split} deferred={deferred} />
            )}

            {!choice && session && (
              <>
                <p>
                  Only part of <code>{state.opened}</code> is blocked?
                </p>
                {sessionPress}
              </>
            )}

            {!plan.whole && !choice && (
              <label className="hatch-remand-column" htmlFor={`${ids}-title`}>
                <span>New epic</span>
                <input
                  id={`${ids}-title`}
                  type="text"
                  value={title}
                  disabled={state.busy}
                  onChange={(e) => split.setTitle(e.target.value)}
                />
              </label>
            )}

            {plan.closes && !choice && <p>{plan.closes}</p>}

            {plan.elsewhere.length > 0 && (
              <ul className="hatch-cascade-list">
                {plan.elsewhere.map((w) => (
                  <li key={w.key}>
                    <code>{w.key}</code>, elsewhere, waits on <code>{w.waitsOn}</code>. It will wait until this is back.
                  </li>
                ))}
              </ul>
            )}

            {/* Nothing is cut in two from here, so nothing waits for both halves. */}
            {plan.waitOnEpic.length > 0 && !choice && (
              <ul className="hatch-cascade-list" aria-label={`Waiting on ${plan.key}`}>
                {plan.waitOnEpic.map((w) => (
                  <li key={w.key}>
                    <label className="hatch-split-tick">
                      <input
                        type="checkbox"
                        checked={!state.notWaiting.has(w.key)}
                        disabled={state.busy}
                        onChange={() => split.toggleNotWaiting(w.key)}
                      />
                      <span>
                        <code>{w.key}</code> {w.title}, waits for both halves
                      </span>
                    </label>
                  </li>
                ))}
              </ul>
            )}

            {plan.hidden > 0 && (
              <p className="text-muted">
                {plan.hidden === 1
                  ? '1 more ticket is under it, or waits on it, that you cannot see.'
                  : `${plan.hidden} more tickets are under it, or wait on it, that you cannot see.`}
              </p>
            )}
          </>
        )}

        {why && <p className="text-muted">{why}</p>}
        {state.error && (
          <p className="text-danger" role="alert">
            {state.error}
          </p>
        )}
      </div>
    </Modal>
  );
}

/** The two sides, moves first. The plan on screen stays drawn while the next is read. */
function Lists({ plan, split, deferred }: { plan: SplitPlan; split: Split; deferred: ReadonlySet<string> }) {
  const { state } = split;
  const sides = splitSides(plan);

  return (
    <div className="hatch-split-sides" aria-busy={state.reading}>
      <section className="hatch-remand-column" aria-label="Moves to a new epic">
        <h4>Moves to a new epic, parked</h4>
        {sides.goes.length === 0 ? (
          <p className="text-muted">Nothing yet.</p>
        ) : (
          <ul className="hatch-split-list">
            {sides.goes.map((row) => (
              <Row key={rowKey(row)} row={row} side="goes" plan={plan} split={split} deferred={deferred} />
            ))}
          </ul>
        )}
      </section>

      <section className="hatch-remand-column" aria-label="Stays, and finishes">
        <h4>Stays, and finishes</h4>
        {plan.done > 0 && <p className="text-muted">{plan.done} done</p>}
        {sides.stays.length === 0 ? (
          <p className="text-muted">Nothing left to finish.</p>
        ) : (
          <ul className="hatch-split-list">
            {sides.stays.map((row) => (
              <Row key={rowKey(row)} row={row} side="stays" plan={plan} split={split} deferred={deferred} />
            ))}
          </ul>
        )}
      </section>
    </div>
  );
}

const rowKey = (row: SplitRow): string => (row.kind === 'cut' ? `cut-${row.cut.key}` : row.ticket.key);

function Row({
  row,
  side,
  plan,
  split,
  deferred,
}: {
  row: SplitRow;
  side: 'goes' | 'stays';
  plan: SplitPlan;
  split: Split;
  deferred: ReadonlySet<string>;
}) {
  if (row.kind === 'cut') {
    return (
      <li className="hatch-split-cut">
        <code>{row.cut.key}</code> {row.cut.title}
        <span className="text-muted">{side === 'goes' ? ' — part of it moves' : ' — part of it stays'}</span>
      </li>
    );
  }

  const { ticket } = row;
  const { state } = split;
  const ticked = isTicked(ticket.key, plan, state.ticks, state.followed);
  const said = side === 'goes' ? <Said ticket={ticket} why={state.why.get(ticket.key)} /> : <span className="text-muted">{ticket.status}</span>;
  const body = (
    <>
      <span>
        <code>{ticket.key}</code> {ticket.title}
      </span>
      {said}
    </>
  );

  return (
    <li className={row.under ? 'hatch-split-under' : undefined}>
      {hasTick(ticket, deferred) ? (
        <label className="hatch-split-tick">
          <input type="checkbox" checked={ticked} disabled={state.busy} onChange={() => split.toggle(ticket.key)} />
          <span className="hatch-split-ticket">{body}</span>
        </label>
      ) : (
        <span className="hatch-split-tick">
          <span className="hatch-split-ticket">{body}</span>
        </span>
      )}
    </li>
  );
}

/** Why a ticket moves: the board's reason where it is stuck itself, and what it waits on where it follows. */
function Said({ ticket, why }: { ticket: SplitTicket; why: string | undefined }) {
  return (
    <>
      {why && <span className="text-muted">{why}</span>}
      {ticket.waitsOn && (
        <span className="text-muted">
          waits on <code>{ticket.waitsOn}</code>
        </span>
      )}
    </>
  );
}
