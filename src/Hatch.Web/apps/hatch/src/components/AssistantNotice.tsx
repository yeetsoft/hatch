import { useState } from 'react';
import { Link } from 'react-router-dom';
import { Button } from '@hatch/ui';
import { sendConversationMessage } from '../api/client';
import { resetClockWords } from '../lib/attention';
import { agoPhrase } from '../lib/claim';
import { message } from '../lib/errors';
import { otherUsable, type Notice } from '../lib/assistantState';
import { failureKindWords } from '../lib/runners';
import { runnerFailureAdvice } from '../lib/runnerFailureRows';
import type { ConversationRunner } from '../types';
import { Command } from './Command';
import { RunnerGlyph } from './RunnerGlyph';

/** A turn to say again, after the runner that had it stopped answering. */
export interface Retry {
  conversationId: string;
  text: string;
  /** Start the conversation's read again, so the new turn shows. */
  restart: () => void;
}

/**
 * What is wrong with the runner, in the log, with what to do about it.
 *
 * Mounted at the foot of a conversation's log by the page and by the docked
 * panel alike. It draws nothing for a notice of null.
 *
 * `onMove` opens a fresh conversation on another runner - the host owns how,
 * since the page and the panel each keep their own box. It never sends.
 */
export function AssistantNotice({
  notice,
  runners,
  facts,
  now,
  retry,
  onMove,
}: {
  notice: Notice | null;
  runners: readonly ConversationRunner[] | null;
  /** The runner the notice is about. */
  facts: ConversationRunner | null;
  now: Date;
  retry: Retry | null;
  onMove: (runner: string) => void;
}) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  if (notice === null) return null;

  const again = async () => {
    if (!retry) return;
    setBusy(true);
    setError(null);
    try {
      await sendConversationMessage(retry.conversationId, retry.text);
      retry.restart();
    } catch (err) {
      setError(message(err));
    } finally {
      setBusy(false);
    }
  };

  const failed = error && (
    <p className="text-danger" role="alert">
      {error}
    </p>
  );

  switch (notice.kind) {
    case 'paused':
      return (
        <p className="hatch-assistant-notice hatch-assistant-notice--quiet text-muted">
          {notice.runner} is paused, and still answers here.
        </p>
      );

    case 'cut':
      return (
        <div className="hatch-assistant-notice hatch-assistant-notice--warn" role="status">
          <p>
            <strong>The answer was cut off.</strong> {notice.runner} stopped answering
            {facts?.lastSeenAt ? ` ${agoPhrase(facts.lastSeenAt, now)}` : ''}. It carries on when {notice.runner} is
            back.
          </p>
          {retry && (
            <div className="hatch-assistant-notice__actions">
              <Button loading={busy} onClick={() => void again()}>
                Try again
              </Button>
            </div>
          )}
          {failed}
        </div>
      );

    case 'usage': {
      const clock = resetClockWords(new Date(notice.until), now);
      const other = otherUsable(runners, notice.runner, now);
      return (
        <div className="hatch-assistant-notice hatch-assistant-notice--danger" role="status">
          <p>
            <strong>
              {notice.runner} is out of usage{clock ? ` until ${clock}` : ''}.
            </strong>{' '}
            Its account has none left, so it cannot answer.
          </p>
          {other && (
            <div className="hatch-assistant-notice__actions">
              <Button onClick={() => onMove(other.name)}>Carry on with {other.name}</Button>
            </div>
          )}
        </div>
      );
    }

    case 'agent':
      return (
        <div className="hatch-assistant-notice hatch-assistant-notice--danger" role="status">
          <p>
            <strong>{notice.runner} cannot answer.</strong> {failureKindWords(notice.failure)}.{' '}
            {runnerFailureAdvice(notice.failure)}
          </p>
          <div className="hatch-assistant-notice__actions">
            <Link to={`/runners/${encodeURIComponent(notice.runner)}`}>Open {notice.runner}</Link>
          </div>
        </div>
      );

    case 'revoked': {
      const other = otherUsable(runners, notice.runner, now);
      return (
        <div className="hatch-assistant-notice hatch-assistant-notice--danger" role="status">
          <p>
            <strong>{notice.runner}&rsquo;s key is revoked.</strong> It cannot answer, and this conversation stays as it
            is.
          </p>
          {other && (
            <div className="hatch-assistant-notice__actions">
              <Button onClick={() => onMove(other.name)}>New conversation on {other.name}</Button>
            </div>
          )}
        </div>
      );
    }

    case 'off':
      return (
        <div className="hatch-assistant-notice hatch-assistant-notice--danger" role="status">
          <p>
            <strong>{notice.runner} offers no conversations.</strong>
            {notice.why ? ` ${notice.why}` : ''}
          </p>
        </div>
      );

    case 'none':
      return (
        <div className="hatch-assistant-notice hatch-assistant-notice--plain">
          <h3>None of your runners is running</h3>
          <ul className="hatch-assistant-notice__runners">
            {(runners ?? []).map((runner) => (
              <li key={runner.name}>
                <RunnerGlyph state="gone" label={`${runner.name} is not running`} />
                <strong>{runner.name}</strong>
                <span className="text-muted">
                  {runner.lastSeenAt ? `last seen ${agoPhrase(runner.lastSeenAt, now)}` : 'never seen'}
                </span>
              </li>
            ))}
          </ul>
          <p className="text-muted">Start one on its own machine. A paused runner answers too.</p>
          <Command command="hatch go-to-work" />
        </div>
      );
  }
}
