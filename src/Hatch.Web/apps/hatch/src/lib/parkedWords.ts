/*
  What a parked ticket says about why it is parked: the few words on its card,
  the sentence under the mark, and the line the peek and the issue page carry.

  Pure, and it reads `parked.pause` rather than working out a reason of its own:
  the server already said which of the three pauses holds the ticket.
*/
import { formatSpan } from './cardAge';
import { agoPhrase } from './claim';
import type { IssueCard } from '../types';

export interface ParkedWords {
  /** The first words on the card, after the pause glyph: `12d`, `with AER-12`, `with its project`. */
  mark: string;
  /** The whole sentence, for the mark's title, with no full stop. */
  hover: string;
  /** The sentence and what brings the ticket back, for the peek and the issue page. */
  line: string;
}

const DAY = 86_400_000;

/** `agoPhrase` up to two weeks, then weeks up to two months, then months. */
export function parkedAgo(since: string, now: Date): string {
  const at = Date.parse(since);
  if (Number.isNaN(at)) return agoPhrase(since, now);
  const days = Math.floor(Math.max(0, now.getTime() - at) / DAY);
  if (days <= 14) return agoPhrase(since, now);
  if (days < 60) return `${Math.floor(days / 7)} weeks ago`;
  return `${Math.floor(days / 30)} months ago`;
}

/** Null where the card is not parked. */
export function parkedWords(
  card: Pick<IssueCard, 'parked' | 'projectKey'>,
  now: Date = new Date(),
): ParkedWords | null {
  const parked = card.parked;
  if (!parked) return null;

  const ago = parkedAgo(parked.since, now);
  const by = parked.by ? ` by ${parked.by}` : '';

  if (parked.pause === 'own') {
    const seconds = Math.max(0, (now.getTime() - Date.parse(parked.since)) / 1000);
    const hover = `Parked ${ago}${by}`;
    return {
      mark: formatSpan(Number.isNaN(seconds) ? 0 : seconds).split(' ')[0],
      hover,
      line: `${hover}. Set its priority to bring it back.`,
    };
  }

  if (parked.pause === 'ancestor') {
    const above = parked.from ?? 'a ticket above it';
    const hover = `Parked with ${above}, ${ago}${by}`;
    const resume = parked.from ? parked.from : 'that ticket';
    return {
      mark: parked.from ? `with ${parked.from}` : 'with a ticket above it',
      hover,
      line: `${hover}. Resume ${resume} to bring back everything under it, or give this ticket a level of its own to run it alone.`,
    };
  }

  const hover = `Parked with project ${card.projectKey}, ${ago}${by}`;
  return {
    mark: 'with its project',
    hover,
    line: `${hover}. An owner resumes the project.`,
  };
}
