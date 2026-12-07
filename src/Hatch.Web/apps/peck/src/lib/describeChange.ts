import { whatOf, type QueuedChange, type What } from '../keep/changes';
import { FIELD_NAMES } from './clashWords';
import { formatTime } from './formatTime';

const WORDS: Record<What, string> = {
  added: 'Added',
  renamed: 'Renamed',
  edited: 'Edited',
  done: 'Done',
  dropped: 'Dropped',
  reopened: 'Reopened',
  moved: 'Moved',
  commented: 'Commented on',
  filed: 'Filed',
  assigned: 'Assigned',
  waited: 'Made wait on a ticket',
  stopped: 'Stopped waiting',
  timed: 'Timed',
  handedOff: 'Handed off',
  sent: 'Marked a draft sent',
};

/** The title of every todo the phone holds, by its key or, for one made here, the id of its make. */
export type Titles = ReadonlyMap<string, string>;

/**
 * One line for a change waiting to be sent: what was done, when, and to which
 * todo - "Done 14:02 · Buy milk". A `today` has no todo: "Moved the line 14:10".
 */
export function describeChange(change: QueuedChange, titles: Titles, zone?: string): string {
  const time = formatTime(change.madeAt, zone);
  if (change.kind === 'today') return `Moved the line ${time}`;
  if (change.kind === 'clock') return `Turned the clock ${change.on ? 'on' : 'off'} ${time}`;
  if (change.kind === 'pick') return `Kept ${change.keep === 'mine' ? 'yours' : 'theirs'} ${time} · ${FIELD_NAMES[change.field]}`;

  const title = change.kind === 'make' ? change.fields.title : titles.get(change.todo);
  const what = `${WORDS[whatOf(change)]} ${time}`;
  return title ? `${what} · ${title}` : what;
}
