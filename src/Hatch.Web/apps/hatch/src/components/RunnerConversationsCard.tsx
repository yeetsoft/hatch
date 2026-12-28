import { useId, useState } from 'react';
import { Card, Text } from '@hatch/ui';
import { putRunnerConversations } from '../api/client';
import { message } from '../lib/errors';
import { isRetired, sessionsRefuse } from '../lib/runners';
import type { Runner, RunnerSession } from '../types';

/**
 * Whether this runner answers conversations, on its page: the owner's switch.
 *
 * Saves when it is flipped, as the Slack switches do. The owner's alone - an
 * admin sees the state and no box - since a conversation is between a person
 * and their own runner. Nothing at all for a runner that is retired or whose
 * key is revoked, where there is nothing to switch.
 */
export function RunnerConversationsCard({
  runner,
  live,
  reload,
}: {
  runner: Runner;
  live: readonly RunnerSession[];
  reload: () => Promise<void>;
}) {
  const hintId = useId();
  const [saving, setSaving] = useState(false);
  const [refusal, setRefusal] = useState<string | null>(null);

  if (isRetired(runner) || runner.revokedAt != null) return null;

  const off = runner.conversationsOff === true;
  const sessionsSay = sessionsRefuse(live);

  const flip = async (on: boolean) => {
    setSaving(true);
    setRefusal(null);
    try {
      await putRunnerConversations(runner.name, on);
      await reload();
    } catch (err) {
      setRefusal(message(err));
    } finally {
      setSaving(false);
    }
  };

  return (
    <Card>
      <h2 className="hatch-section-title">Conversations</h2>
      {sessionsSay !== null && <Text>Off: {sessionsSay}</Text>}
      {runner.canSwitchConversations ? (
        <>
          <label>
            <input
              type="checkbox"
              checked={!off}
              disabled={saving}
              aria-describedby={hintId}
              onChange={(e) => void flip(e.target.checked)}
            />{' '}
            Answer conversations
          </label>
          <Text tone="muted" id={hintId}>
            Clear it and the Assistant offers no conversation on this runner, and what is queued on it ends.
          </Text>
        </>
      ) : (
        <Text tone="muted">
          {off ? 'Its owner has turned conversations off.' : 'Answers conversations.'} Only its owner can change that.
        </Text>
      )}
      {refusal && (
        <Text tone="danger" role="alert">
          {refusal}
        </Text>
      )}
    </Card>
  );
}
