import { whatOf, type Aside, type QueuedChange, type What } from '../keep/changes';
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

  const title = change.kind === 'make' ? change.fields.title : titles.get(change.todo);
  const what = `${WORDS[whatOf(change)]} ${time}`;
  return title ? `${what} · ${title}` : what;
}

/** One line for a change Hatch held back: the change, then why. */
export function describeAside(aside: Aside, titles: Titles, zone?: string): string {
  const line = describeChange(aside.change, titles, zone);
  if (aside.why.kind === 'refused') return `${line} · ${aside.why.reason}`;
  return `${line} · Changed on Hatch meanwhile: ${aside.why.held.map((held) => held.field).join(', ')}`;
}
