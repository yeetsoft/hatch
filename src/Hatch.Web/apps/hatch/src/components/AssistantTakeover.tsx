import { Button } from '@hatch/ui';
import { minutesPhrase, type TakeoverView } from '../lib/assistantTakeover';
import type { TakeoverMark as Mark } from '../lib/conversationLines';

/** What the board refused the last press with, in its own sentence. */
function Refused({ error }: { error: string | null }) {
  return error ? (
    <p className="text-danger hatch-assistant-takeover__error" role="alert">
      {error}
    </p>
  ) : null;
}

/** Across the top of a conversation that holds its runner's machine, or is giving it back. */
export function TakeoverBand({
  runner,
  returning = false,
  busy = false,
  error = null,
  onGive,
}: {
  runner: string;
  returning?: boolean;
  busy?: boolean;
  error?: string | null;
  onGive: () => void;
}) {
  return (
    <div className="hatch-assistant-band">
      <p>
        {returning ? (
          <strong>Giving {runner} back</strong>
        ) : (
          <>
            <strong>{runner} is yours.</strong> Its loop is stopped. This conversation can change code in every repository{' '}
            {runner} serves.
          </>
        )}
      </p>
      {!returning && (
        <Button disabled={busy} onClick={onGive}>
          Give back
        </Button>
      )}
      <Refused error={error} />
    </div>
  );
}

/** Asks whether to take the runner over, and when where it is on a ticket. */
export function OfferCard({
  runner,
  view,
  busy = false,
  error = null,
  onTake,
  onDismiss,
}: {
  runner: string;
  view: TakeoverView;
  busy?: boolean;
  error?: string | null;
  onTake: (when: 'after' | 'now') => void;
  onDismiss: () => void;
}) {
  const { key } = view;
  return (
    <div className="hatch-assistant-offer" role="group" aria-label={`Take over ${runner}`}>
      <p>
        <strong>Take over {runner}?</strong> It stops taking tickets while this conversation holds it.
      </p>
      {key && (
        <p className="hatch-assistant-offer__muted">
          {runner} is working {key}, {minutesPhrase(view.minutes)} so far.
        </p>
      )}
      <div className="hatch-assistant-offer__actions">
        {/* Idle asks `after`, so that a ticket claimed meanwhile is not set aside. */}
        <Button variant="primary" disabled={busy} onClick={() => onTake('after')}>
          {key ? `After ${key}` : 'Take over'}
        </Button>
        {key && (
          <Button disabled={busy} onClick={() => onTake('now')}>
            Now
          </Button>
        )}
        <Button disabled={busy} onClick={onDismiss}>
          Not now
        </Button>
      </div>
      {key && (
        <p className="hatch-assistant-offer__fine">
          <strong>After {key}</strong> waits for it to finish. <strong>Now</strong> sets it aside: its work is pushed to its
          branch and the ticket goes back to the queue.
        </p>
      )}
      <Refused error={error} />
    </div>
  );
}

/** Asked for and not yet held: what it waits on, and the way out. */
export function WaitingLine({
  runner,
  view,
  busy = false,
  error = null,
  onNow,
  onCancel,
}: {
  runner: string;
  view: TakeoverView;
  busy?: boolean;
  error?: string | null;
  onNow: () => void;
  onCancel: () => void;
}) {
  const { key, when } = view;
  const after = key !== null && when === 'after';
  return (
    <div className="hatch-assistant-offer hatch-assistant-offer--waiting">
      <p>
        {!key
          ? `Waiting for ${runner} to stand down`
          : after
            ? `Waiting for ${key} to finish on ${runner}, ${minutesPhrase(view.minutes)} so far`
            : `Setting ${key} aside on ${runner}`}
      </p>
      <div className="hatch-assistant-offer__actions">
        {after && (
          <Button disabled={busy} onClick={onNow}>
            Take over now
          </Button>
        )}
        <Button disabled={busy} onClick={onCancel}>
          Cancel
        </Button>
      </div>
      <Refused error={error} />
    </div>
  );
}

/** The machine taken or given back, at its place in the conversation. */
export function TakeoverMark({ mark }: { mark: Mark }) {
  const at = new Date(mark.at).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
  return (
    <div className="hatch-assistant-moment">
      <p className="hatch-assistant-pill">
        {mark.summary} · {at}
      </p>
      {mark.details.length > 0 && (
        <ul className="hatch-assistant-pill__details">
          {mark.details.map((detail, index) => (
            <li key={index}>{detail}</li>
          ))}
        </ul>
      )}
    </div>
  );
}
