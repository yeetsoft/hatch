/* How an issue's two texts are named and written - pure, so the issue page and
   the board's peek draw the same words and send the same request and cannot
   drift. The description is a person's; the Specification is what Hatch has to
   say about the issue (HA-2918). */

import type { IssuePatchRequest, IssueWriterKind } from '../types';

export type IssueText = 'description' | 'specification';

/** "Description", with a note only where a person wrote it - a description a
    key wrote, or one nobody is recorded as writing, says no more. */
export function descriptionHeading(kind: IssueWriterKind | null | undefined): string {
  return kind === 'person' ? 'Description, written by a person' : 'Description';
}

/** Who wrote the Specification, where that is known. */
export function specificationHeading(kind: IssueWriterKind | null | undefined): string {
  if (kind === 'key') return 'Specification, written by Hatch';
  if (kind === 'person') return 'Specification, edited by a person';
  return 'Specification';
}

/** An issue shows a Specification section only once it holds one. */
export function hasSpecification(text: string | null | undefined): boolean {
  return !!text && text.trim().length > 0;
}

/** A description holds words only once it is more than white space. */
export function hasDescription(text: string | null | undefined): boolean {
  return !!text && text.trim().length > 0;
}

/** What stands where an issue with only a Specification has no description. It
    names no writer: a person may once have cleared it, and "written by a
    person" over nothing would say they wrote words they did not. */
export const NO_DESCRIPTION_LINE = 'No person has written a description.';

/** The name a history records for a caller Hatch could not identify
    (LeftWholeReasons.UnattributedName). It is left whole whoever holds it
    today, so its sentence says what it is. */
const UNATTRIBUTED_NAME = 'operator';

/** The line a ticket left whole carries under the description's heading, or
    null where the board says nothing of the sort. The sentences are the ones
    `hatch show` says (LeftWholeSentence), so the page and the command line
    agree. A reason this build does not know draws no line rather than a word it
    cannot explain. */
export function leftWholeLine(reason: string | null | undefined, name: string | null | undefined): string | null {
  const named = name ? `the name "${name}"` : 'a name';
  const sentence =
    reason === 'unknown_writer' && name === UNATTRIBUTED_NAME
      ? `part of its history was written under "${name}", the name Hatch gives a caller it cannot identify`
      : reason === 'unknown_writer'
        ? `${named} in its history is no person's and no key's today`
        : reason === 'shared_name'
          ? `${named} in its history is both a person's and a key's`
          : reason === 'person_after_session'
            ? 'a person edited the description after a session rewrote it'
            : reason === 'broken_history'
              ? 'its history does not join up'
              : null;
  return sentence === null
    ? null
    : `Left whole when old tickets were split: ${sentence}. Editing the description takes this line away.`;
}

/** The button that opens the description for its first writing. */
export const ADD_DESCRIPTION_LABEL = 'Add a description';

/** The patch that saves one text and leaves the other alone: saving the
    Specification must never re-send the description, which would overwrite a
    person's edit made elsewhere in the meantime. */
export function textPatch(which: IssueText, next: string): IssuePatchRequest {
  return which === 'specification' ? { specification: next } : { description: next };
}
