import { useId, useState } from 'react';
import { Link } from 'react-router-dom';
import { Button, Text } from '@hatch/ui';
import { giveRunnerBack } from '../lib/giveRunnerBack';
import { takenOverSince } from '../lib/runners';
import { RunnerGlyph } from './RunnerGlyph';
import type { Runner } from '../types';

/**
 * The band on a runner's page while a conversation has hold of it: who, since
 * when, and that its loop takes no ticket until it is given back.
 *
 * **Give back** is there only for the caller the server says may use it, and
 * only while the runner is held: once it is `returning`, its loop is already
 * putting its tree right and there is nothing to press. The conversation's link
 * is there only where the server named the conversation, which it does for its
 * own person alone. Nothing at all for a runner no conversation holds.
 */
export function RunnerTakeoverCard({ runner, reload }: { runner: Runner; reload: () => Promise<void> }) {
  const hintId = useId();
  const [saving, setSaving] = useState(false);
  const [refusal, setRefusal] = useState<string | null>(null);

  const held = runner.takenOver;
  if (!held) return null;

  const returning = held.state === 'returning';
  const canGiveBack = held.canGiveBack && !returning;

  const giveBack = async () => {
    setSaving(true);
    setRefusal(null);
    try {
      setRefusal(await giveRunnerBack(runner.name, reload));
    } finally {
      setSaving(false);
    }
  };

  return (
    <section className="hatch-takeover-band" aria-label="Taken over">
      <div className="hatch-takeover-band__words">
        <RunnerGlyph state="held" label="Taken over" />
        <Text as="span">
          {returning
            ? 'Being given back. Its loop is putting its tree right.'
            : `Taken over by ${held.by} since ${takenOverSince(held, new Date())}. Its loop takes no ticket until it is given back.`}
        </Text>
      </div>
      {(canGiveBack || held.conversationId) && (
        <div className="hatch-takeover-band__actions">
          {canGiveBack && (
            <Button disabled={saving} aria-describedby={hintId} onClick={() => void giveBack()}>
              Give back
            </Button>
          )}
          {held.conversationId && (
            <Link to={`/assistant/${encodeURIComponent(held.conversationId)}`}>
              {held.conversationTitle || 'Open the conversation'}
            </Link>
          )}
        </div>
      )}
      {canGiveBack && (
        <Text tone="muted" id={hintId}>
          Giving it back stops the conversation's open turn.
        </Text>
      )}
      {refusal && (
        <Text tone="danger" role="alert">
          {refusal}
        </Text>
      )}
    </section>
  );
}
