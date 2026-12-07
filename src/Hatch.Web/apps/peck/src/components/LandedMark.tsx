import { landedWords, type Landed } from '../lib/landed';

/**
 * The mark on a todo that is in the inbox because its ticket landed or was
 * shelved (HA-3069): "Landed: HA-12, Title, Review" or "Shelved: ...". It is
 * words, with the word first, and never colour alone. Where the reader may
 * not see the ticket it says only that a ticket landed.
 *
 * `quiet` hides it from a screen reader, for where the same words are already
 * spoken ahead of the title (Sort).
 */
export function LandedMark({ landed, quiet = false }: { landed: Landed; quiet?: boolean }) {
  const words = landedWords(landed);
  const label = landed.kind === 'shelved' ? 'Shelved' : 'Landed';
  const lead = !landed.hidden && words.startsWith(label) ? label : '';

  return (
    <p className={`peck-landed-mark peck-landed-mark--${landed.kind}`} data-landed={landed.kind} aria-hidden={quiet ? true : undefined}>
      {lead !== '' ? (
        <>
          <span className="peck-landed-word">{lead}</span>
          {words.slice(lead.length)}
        </>
      ) : (
        words
      )}
    </p>
  );
}
