import { deleteRunnerTakeover } from '../api/client';
import { announceAssistantSeen } from './assistantSeen';
import { message } from './errors';

/**
 * Gives a runner back, then reads it again. Returns what the server refused
 * with, or null: a 409 after a race means nobody holds it any more, and the
 * reload shows that, so a refusal is said and never stops the read.
 */
export async function giveRunnerBack(name: string, reload: () => Promise<void>): Promise<string | null> {
  let refusal: string | null = null;
  try {
    await deleteRunnerTakeover(name);
    // The Assistant's amber mark clears at once, not on its next poll.
    announceAssistantSeen();
  } catch (err) {
    refusal = message(err);
  }
  try {
    await reload();
  } catch (err) {
    refusal ??= message(err);
  }
  return refusal;
}
