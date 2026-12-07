import { useEffect, useRef, useState, type Ref } from 'react';
import { keep, type CallOutcome, type OwnKey } from '../keep';
import { agentChoices, NO_AGENT } from '../lib/agentChoices';
import type { Choice } from '../lib/choice';
import { useFocusBack } from '../lib/useFocusBack';
import { useSignal } from '../lib/useSignal';
import { ChoiceList } from './FieldSheet';
import { Sheet } from './Sheet';

/** Said under the row, where there is no signal to let a key in or take one out by. */
export const AGENT_NEEDS_SIGNAL = 'Changing your agent needs signal.';

/** What a call that did not change the agent says. */
export function agentSentence(outcome: Exclude<CallOutcome, { kind: 'ok' }>): string {
  switch (outcome.kind) {
    case 'refused':
      return outcome.sentence;
    case 'no-signal':
      return AGENT_NEEDS_SIGNAL;
    case 'signed-out':
      return 'Sign in again to change your agent.';
    case 'failed':
      return 'Hatch could not change your agent. Try again.';
  }
}

/** What Confirm asks before a swap or a removal goes through: how many open todos come back to the reader. */
export function comingBack(openCount: number): string {
  if (openCount === 0) return 'None will come back to you.';
  return openCount === 1 ? '1 will come back to you.' : `${openCount} will come back to you.`;
}

export type AgentPhase = 'pick' | 'confirm';

export type AgentDecision = { kind: 'ignore' } | { kind: 'apply'; choice: Choice } | { kind: 'confirm'; choice: Choice };

/**
 * What tapping a choice in the picker does. The one already in does nothing. A key brought in where
 * there was no prior agent goes through at once; anything else - a swap, or taking the agent out -
 * is held to confirm first, since a prior agent's open todos come back to the reader.
 */
export function decideChoice(agentName: string | null, choice: Choice): AgentDecision {
  if (choice.current) return { kind: 'ignore' };
  return agentName === null ? { kind: 'apply', choice } : { kind: 'confirm', choice };
}

/** The row itself: what the reader's agent is now, and the button that opens the picker. Pure. */
export function AgentRow({ agentName, signal, buttonRef, onOpen }: { agentName: string | null; signal: boolean; buttonRef?: Ref<HTMLButtonElement>; onOpen?: () => void }) {
  const value = agentName ?? 'None';
  return (
    <>
      <button ref={buttonRef} type="button" className="peck-field-button" disabled={!signal} aria-haspopup="dialog" aria-label={`Your agent: ${value}. Change`} onClick={onOpen}>
        Your agent: {value}
      </button>
      {!signal && <p className="peck-field-note">{AGENT_NEEDS_SIGNAL}</p>}
    </>
  );
}

export type AgentBodyProps = {
  agentName: string | null;
  keys: readonly OwnKey[] | null;
  /** True once a read of the caller's own keys has been tried, so "no keys" is not said before it comes back. */
  asked: boolean;
  signal: boolean;
  busy: boolean;
  phase: AgentPhase;
  /** The choice picked, waiting on Confirm; set only once `phase` is `confirm`. */
  pending: Choice | null;
  /** The outgoing agent's open todos in this list, counted by the caller. */
  openCount: number;
  sentence: string | null;
  onChoose?: (id: string) => void;
  onConfirm?: () => void;
  onBack?: () => void;
};

/** What the sheet says and offers, for one state: the keys to pick from, or the swap or removal to confirm first. Pure. */
export function AgentBody({ agentName, keys, asked, signal, busy, phase, pending, openCount, sentence, onChoose, onConfirm, onBack }: AgentBodyProps) {
  if (phase === 'confirm' && pending) {
    return (
      <>
        <p>{comingBack(openCount)}</p>
        <div className="peck-sheet-actions">
          <button type="button" className="peck-button" disabled={busy || !signal} onClick={onConfirm}>
            Confirm
          </button>
          <button type="button" className="peck-sheet-choice" disabled={busy} onClick={onBack}>
            Back
          </button>
        </div>
        {sentence !== null && (
          <p role="alert" className="peck-field-error">
            {sentence}
          </p>
        )}
      </>
    );
  }

  if (keys !== null && keys.length === 0) {
    return (
      <>
        <p>You have no keys.</p>
        <p className="peck-field-note">
          A key is made on the Runners page. See <a href="/docs/peck#setting-up-your-agent">Setting up your agent</a>.
        </p>
      </>
    );
  }

  return (
    <>
      {keys === null && asked && <p className="peck-field-note">Peck could not read your keys.</p>}
      {keys !== null && <ChoiceList choices={agentChoices(keys, agentName)} onChoose={(id) => onChoose?.(id)} />}
      {!signal && <p className="peck-field-note">{AGENT_NEEDS_SIGNAL}</p>}
      {sentence !== null && (
        <p role="alert" className="peck-field-error">
          {sentence}
        </p>
      )}
    </>
  );
}

/**
 * The row for the reader's own agent, and the picker it opens: the reader's own live keys and
 * None. Picking a different key than the one already in - or None, taking it out - is held for a
 * second look when there was a prior agent to replace, since that hands its open todos back; it
 * goes through at once where there was none (`decideChoice`). Needs signal and is never queued, so
 * with no signal the row says so and opens nothing.
 */
export function AgentField({ listKey, agentName, openCount }: { listKey: string; agentName: string | null; openCount: number }) {
  const signal = useSignal();
  const [open, setOpen] = useState(false);
  const [keys, setKeys] = useState<OwnKey[] | null>(null);
  const [asked, setAsked] = useState(false);
  const [phase, setPhase] = useState<AgentPhase>('pick');
  const [pending, setPending] = useState<Choice | null>(null);
  const [busy, setBusy] = useState(false);
  const [sentence, setSentence] = useState<string | null>(null);
  const button = useRef<HTMLButtonElement>(null);
  useFocusBack(open, button);

  useEffect(() => {
    if (!open) return;
    let live = true;
    void keep.readOwnKeys().then((read) => {
      if (!live) return;
      setKeys(read);
      setAsked(true);
    });
    return () => {
      live = false;
    };
  }, [open]);

  function reset() {
    setOpen(false);
    setPhase('pick');
    setPending(null);
    setSentence(null);
  }

  async function apply(choice: Choice) {
    setBusy(true);
    setSentence(null);
    const outcome = choice.id === NO_AGENT ? await keep.removeAgent(listKey) : await keep.putAgent(listKey, choice.id);
    setBusy(false);
    if (outcome.kind === 'ok') reset();
    else setSentence(agentSentence(outcome));
  }

  return (
    <>
      <AgentRow agentName={agentName} signal={signal} buttonRef={button} onOpen={() => setOpen(true)} />
      {open && (
        <Sheet title="Your agent" onClose={reset}>
          <AgentBody
            agentName={agentName}
            keys={keys}
            asked={asked}
            signal={signal}
            busy={busy}
            phase={phase}
            pending={pending}
            openCount={openCount}
            sentence={sentence}
            onChoose={(id) => {
              const choice = agentChoices(keys ?? [], agentName).find((one) => one.id === id);
              if (!choice) return;
              const decision = decideChoice(agentName, choice);
              setSentence(null);
              if (decision.kind === 'apply') void apply(decision.choice);
              else if (decision.kind === 'confirm') {
                setPending(decision.choice);
                setPhase('confirm');
              }
            }}
            onConfirm={() => {
              if (pending) void apply(pending);
            }}
            onBack={() => {
              setPhase('pick');
              setPending(null);
              setSentence(null);
            }}
          />
        </Sheet>
      )}
    </>
  );
}
