import type { ClashField } from '../keep/changes';
import { formatDate } from './formatDate';

/** What a field holding nothing says. */
export const EMPTY = 'empty';

const STATES: Record<string, string> = { open: 'Open', done: 'Done', dropped: 'Dropped' };

const text = (value: unknown): string => (typeof value === 'string' ? value.trim() : '');

/**
 * What one side of a clash holds, as a person reads it on a card. `value` is
 * what Hatch sent: a string for most fields, `{ name }` for who asked, `{ kind,
 * quote }` for where it came from, true or false
 * for the client's report. A field with nothing in it says `empty`.
 */
export function drawField(field: ClashField, value: unknown, zone?: string): string {
  const drawn = draw(field, value, zone);
  return drawn === '' ? EMPTY : drawn;
}

function draw(field: ClashField, value: unknown, zone?: string): string {
  // Nobody has it is a value, not a blank.
  if (field === 'assignee' && (value === null || value === undefined)) return 'Nobody';
  if (value === null || value === undefined) return '';

  switch (field) {
    case 'dueAt': {
      const due = text(value);
      return due === '' ? '' : formatDate(due, zone);
    }
    case 'askedBy':
      return text((value as { name?: unknown }).name);
    case 'source': {
      const { kind, quote, name } = value as { kind?: unknown; quote?: unknown; name?: unknown };
      const [q, n] = [text(quote), text(name)];
      if (q !== '' && n !== '') return `${n}: ${q}`;
      return q || n || text(kind);
    }
    case 'leftOutOfReport':
      return value === true ? 'Left out' : 'Included';
    case 'state': {
      const state = text(value);
      return STATES[state] ?? state;
    }
    case 'assignee': {
      const { to, note, name } = value as { to?: { name?: unknown } | null; note?: unknown; name?: unknown };
      // What was sent has `to`: who it was handed to, and the note under it. What is there now is a person, or nobody.
      if (to !== undefined) {
        const [who, said] = [text(to?.name), text(note)];
        const line = who === '' ? '' : `To ${who}`;
        return said === '' ? line : line === '' ? `"${said}"` : `${line}\n"${said}"`;
      }
      return text(name) || 'Nobody';
    }
    default:
      return text(value);
  }
}
