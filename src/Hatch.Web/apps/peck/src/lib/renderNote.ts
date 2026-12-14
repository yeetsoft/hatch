import { ticketHref } from '../components/TicketChips';
import { renderMarkdown } from './renderMarkdown';
import { keyPattern } from './ticketKeys';

/** One tag of serialized HTML, whole: an attribute's quoted value may hold a `>`. */
const TAG = /(<\/?[A-Za-z][^\s>/]*(?:"[^"]*"|'[^']*'|[^>"'])*>)/;
const TAG_NAME = /^<(\/?)([A-Za-z][^\s>/]*)/;

/** Where a key is left as it is: inside a link, a code span or a code block. */
const SKIPPED = new Set(['a', 'code', 'pre']);

/**
 * `text` - a run of already-escaped text between two tags - with each key of `named` made a link to its ticket.
 * The text is kept as it was typed: `ha-12` stays `ha-12`, and the link is found by the key upper-cased.
 */
function linked(text: string, named: ReadonlySet<string>): string {
  let out = '';
  let last = 0;
  for (const match of text.matchAll(keyPattern())) {
    const key = `${match[1]}-${match[2]}`.toUpperCase();
    if (!named.has(key)) continue;
    out += `${text.slice(last, match.index)}<a class="peck-ticket-link" href="${ticketHref(key)}" target="_blank" rel="noopener noreferrer">${match[0]}</a>`;
    last = match.index + match[0].length;
  }
  return last === 0 ? text : out + text.slice(last);
}

/**
 * A note's text rendered to sanitized HTML, as `renderMarkdown` does, with each key in it that names one of the
 * session's `tickets` made a link to the ticket on the board. A key Hatch did not name, one the reader may not
 * see (it has an empty key), and one inside a link or code stay text.
 *
 * It works on the sanitized markup, so no markup that `renderMarkdown` took out is put back: the only thing added is
 * the link, built from a key that holds letters, digits and a dash.
 */
export function renderNote(source: string, tickets: readonly { key: string }[]): string {
  const clean = renderMarkdown(source);
  const named = new Set(tickets.filter((ticket) => ticket.key !== '').map((ticket) => ticket.key.toUpperCase()));
  if (named.size === 0) return clean;

  // How many of the skipped elements the markup is inside of: a key is a link only where it is none.
  let inside = 0;
  return clean
    .split(TAG)
    .map((part, index) => {
      if (index % 2 === 1) {
        const tag = TAG_NAME.exec(part);
        const name = tag?.[2].toLowerCase();
        if (tag !== null && name !== undefined && SKIPPED.has(name)) inside = Math.max(0, inside + (tag[1] === '/' ? -1 : 1));
        return part;
      }
      return inside > 0 ? part : linked(part, named);
    })
    .join('');
}
