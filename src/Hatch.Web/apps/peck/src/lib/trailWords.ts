import type { TodoEvent } from '../keep/types';
import { formatDate } from './formatDate';
import { formatTime } from './formatTime';

type Obj = Record<string, unknown>;
const isObj = (value: unknown): value is Obj => typeof value === 'object' && value !== null;
const str = (value: unknown): string | null => (typeof value === 'string' ? value : null);

/** `{ name }`'s name, where it has a name worth saying. */
function nameOf(value: unknown): string | null {
  if (!isObj(value)) return null;
  const name = str(value.name);
  return name && name.trim() ? name.trim() : null;
}

const STATE_WORDS: Record<string, string> = { done: 'marked it done', dropped: 'dropped it', open: 'reopened it' };

/** What one event did, in words, with no time: `wordsFor`'s own switch, one case per kind a todo has. */
function wordsFor(event: TodoEvent, zone?: string): string {
  const actor = event.actor;
  const payload = isObj(event.payload) ? event.payload : {};

  switch (event.kind) {
    case 'created':
      return `${actor} added it`;

    case 'retitled': {
      const to = str(payload.to);
      return to ? `${actor} renamed it to “${to}”` : `${actor} renamed it`;
    }

    case 'status_changed': {
      // HA-3028 adds `state`; an event written before that names the columns instead.
      const state = str(payload.state);
      if (state) return `${actor} ${STATE_WORDS[state] ?? 'changed its state'}`;
      const column = str(payload.to);
      return column ? `${actor} moved it to ${column}` : `${actor} changed its state`;
    }

    case 'inbox_changed': {
      // HA-3064 says why a ticket sent the todo back; a person's own press says nothing.
      const reason = str(payload.reason);
      if (reason === 'landed') return 'Its ticket landed, so it came back to the inbox';
      if (reason === 'shelved') return 'Its ticket was shelved, so it came back to the inbox';
      return payload.to ? `${actor} placed it` : `${actor} sent it back to the inbox`;
    }

    case 'due_changed': {
      const to = str(payload.to);
      return to ? `${actor} set the due date to ${formatDate(to, zone)}` : `${actor} cleared the due date`;
    }

    case 'asked_by_changed': {
      const to = nameOf(payload.to);
      return to ? `${actor} said ${to} asked` : `${actor} cleared who asked`;
    }

    case 'source_changed':
      return payload.to == null ? `${actor} cleared where it came from` : `${actor} changed where it came from`;

    case 'needs_ticket_changed':
      return payload.to === true ? `${actor} marked it as needing a ticket` : `${actor} cleared the ticket mark`;

    case 'left_out_of_report_changed':
      return payload.to === true ? `${actor} left it out of the client's report` : `${actor} put it back in the client's report`;

    case 'assignee_changed': {
      const to = nameOf(payload.to);
      if (to) return `${actor} gave it to ${to}`;
      const from = nameOf(payload.from);
      return from ? `${actor} took it off ${from}` : `${actor} said nobody has it`;
    }

    case 'drafted':
      return `${actor} wrote a draft`;

    case 'draft_sent':
      return `${actor} said the draft was sent`;

    // The second names the first it was split off; the first, the second it was split into.
    case 'split': {
      const into = str(payload.into);
      if (into) return `${actor} split it in two, making ${into}`;
      const from = str(payload.from);
      return from ? `${actor} split it off ${from}` : `${actor} split it`;
    }

    default:
      return `${actor} changed something`;
  }
}

/** The time an event carries, both where it arrived later than it happened (HA-2992). */
function timeWords(event: TodoEvent, zone?: string): string {
  const at = formatTime(Date.parse(event.at), zone);
  if (!event.arrivedAt) return at;

  const arrived = formatTime(Date.parse(event.arrivedAt), zone);
  return arrived === at ? at : `${at} · arrived ${arrived}`;
}

/** One line of the todo's trail: what happened, who did it, and when - both times where they differ. */
export function trailWords(event: TodoEvent, zone?: string): string {
  return `${wordsFor(event, zone)} · ${timeWords(event, zone)}`;
}
