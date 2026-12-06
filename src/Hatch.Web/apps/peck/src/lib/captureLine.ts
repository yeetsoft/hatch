import type { MakeFields } from '../keep/changes';
import type { Reading } from './readLine';

/** The longest title Hatch keeps (`EfHatchIssue.MaxTitleLength`), checked here so the bar never sends a line it will be refused for. */
export const TITLE_MOST = 300;

/** What a line too long is told, under the bar. */
export const TOO_LONG = `A todo's title can be at most ${TITLE_MOST} characters. Shorten it and try again.`;

/**
 * What pressing Enter on a line comes to: nothing, a sentence and the text left
 * as typed, or one todo. `placeToday` is where `!` asks for the todo to be
 * placed in today, which it is not once the todo is someone else’s.
 */
export type CaptureOutcome =
  | { kind: 'nothing' }
  | { kind: 'refused'; sentence: string }
  | { kind: 'make'; title: string; fields: MakeFields; placeToday: boolean };

/**
 * What the capture bar does with `typed`, read as `read`. A line with no title
 * once its marks are gone makes nothing and says nothing; a title over the
 * limit is refused with a sentence; any other line is one new todo carrying
 * every field the line sets, and nothing it does not.
 */
export function captureOutcome(typed: string, read: Reading): CaptureOutcome {
  const title = read.title.trim();
  if (typed.trim() === '' || title === '') return { kind: 'nothing' };
  if (title.length > TITLE_MOST) return { kind: 'refused', sentence: TOO_LONG };

  const fields: MakeFields = { title, source: CAPTURE_SOURCE };
  if (read.askedBy) fields.askedBy = read.askedBy;
  if (read.assignee) fields.assignee = { kind: 'person', id: read.assignee.personId };
  if (read.dueAt) fields.dueAt = read.dueAt;
  if (read.needsTicket) fields.needsTicket = true;
  return { kind: 'make', title, fields, placeToday: read.today && !read.assignee };
}

/** What a todo made from the bar says it came from. Meeting mode sets `meeting` instead. */
export const CAPTURE_SOURCE = { kind: 'other' } as const;
