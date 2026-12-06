import { todoOf, type Aside, type ClashField } from '../keep/changes';
import { describeChange, type Titles } from './describeChange';

/**
 * One thing the person has to answer: a field two people changed, or a change
 * Hatch refused. A clash holding three fields is three questions; they are
 * asked one at a time.
 */
export type Question =
  | {
      kind: 'clash';
      /** The set-aside row this is a field of, and the field. Together they are the question. */
      asideId: string;
      field: ClashField;
      /** The todo it is about, for the line under the heading; null where its title is not known. */
      todo: string | null;
      /** The todo as the change names it (its key, or the id of its make), for narrowing to one todo; null where the change names none. */
      todoKey: string | null;
      sent: unknown;
      now: unknown;
      /** Who changed it meanwhile; null where Hatch did not say. */
      by: string | null;
      /** When this person made theirs, and when the other was made, on each clock; null where not said. */
      madeAt: number;
      at: number | null;
    }
  | {
      kind: 'refused';
      asideId: string;
      /** What was done, when, and to which todo. */
      line: string;
      /** Hatch's sentence. */
      reason: string;
      /** The text the change carried, to copy back out; null where it carried none. */
      text: string | null;
    };

/** The text a change carries, so that a refusal does not lose what somebody typed. Null where there is none. */
function textOf(row: Aside): string | null {
  const { change } = row;
  const texts: (string | undefined)[] = [];
  if (change.kind === 'make') texts.push(change.fields.title, change.fields.description);
  else if (change.kind === 'edit') texts.push(change.fields.title?.to, change.fields.description?.to, change.fields.specification?.to);
  else if (change.kind === 'comment') texts.push(change.body);
  const kept = texts.filter((text): text is string => text !== undefined && text.trim() !== '');
  return kept.length > 0 ? kept.join('\n\n') : null;
}

/** What is set aside, flattened to the questions it holds, in the order they were made. */
export function questionsFrom(aside: readonly Aside[], titles: Titles, zone?: string): Question[] {
  return aside.flatMap((row): Question[] => {
    if (row.why.kind === 'refused') {
      return [{ kind: 'refused', asideId: row.id, line: describeChange(row.change, titles, zone), reason: row.why.reason, text: textOf(row) }];
    }
    return row.why.held.map((held) => ({
      kind: 'clash',
      asideId: row.id,
      field: (row.change.kind === 'pick' ? row.change.field : held.field) as ClashField,
      todo: titles.get(todoOf(row.change) ?? '') ?? null,
      todoKey: todoOf(row.change),
      sent: held.sent,
      now: held.now,
      by: held.by,
      madeAt: row.change.madeAt,
      at: held.at === null ? null : Date.parse(held.at),
    }));
  });
}
