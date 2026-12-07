import { MOST_NEIGHBOURS, type ChangeInput } from '../keep/changes';

/**
 * The id today's line has among the rows in the one order a drag works on:
 * `[...before, LINE_ID, ...next]`. Never a todo's key, which Hatch writes as a
 * project key and a number, and never the id of a todo made on the phone, which
 * is a UUID.
 */
export const LINE_ID = 'today-line';

/** The row just above the line in `order`; '' where nothing is above it, so nothing is today. */
function anchorOf(order: readonly string[]): string {
  const at = order.indexOf(LINE_ID);
  return at > 0 ? order[at - 1] : '';
}

const withoutLine = (order: readonly string[]) => order.filter((id) => id !== LINE_ID);

const sameOrder = (a: readonly string[], b: readonly string[]) => a.length === b.length && a.every((id, index) => id === b[index]);

/**
 * What a drop writes, in the order it is sent: the changes for `keep.change`,
 * none where `after` is `before`.
 *
 * `before` and `after` are the one order a drag works on, every placed row and
 * the line among them (`LINE_ID`); `moved` is the row that was dragged. The
 * moved row is put by the todos it now sits between, up to `MOST_NEIGHBOURS`
 * each side, nearest first, the line left out - never by a number. Where only
 * the line lay between two rows, and so the rows' own order is unchanged, no
 * place is written at all.
 *
 * Hatch keeps the line under a todo, not at a rank: a place leaves it under the
 * same one, and steps it up to the row above when that one is itself moved
 * (`TodosController.PutTodoPlace`; `keep/overlay.ts` does the same on the
 * phone). So the row a drop leaves above the line is worked out as Hatch will
 * leave it, and a `today` follows only where it is not the one the drop shows.
 * A row dropped just above the line is the case that needs it: the same rank
 * slot as just below, and only the line's own anchor says which side it is on.
 *
 * Dragging the line itself leaves the rows' own order unchanged, so the
 * `place` block below is skipped; the `anchor`/`wanted` comparison that
 * follows is what writes the `today` change.
 */
export function rankDrop(input: { list: string; moved: string; before: readonly string[]; after: readonly string[] }): ChangeInput[] {
  const { list, moved, before, after } = input;
  if (sameOrder(before, after)) return [];

  const rowsBefore = withoutLine(before);
  const rowsAfter = withoutLine(after);
  const changes: ChangeInput[] = [];

  // Where the line stands once Hatch has done what the changes so far say.
  let anchor = anchorOf(before);

  if (!sameOrder(rowsBefore, rowsAfter)) {
    const at = rowsAfter.indexOf(moved);
    changes.push({
      kind: 'place',
      todo: moved,
      above: rowsAfter.slice(Math.max(at - MOST_NEIGHBOURS, 0), at).reverse(),
      below: rowsAfter.slice(at + 1, at + 1 + MOST_NEIGHBOURS),
    });
    if (anchor === moved) anchor = rowsBefore[rowsBefore.indexOf(moved) - 1] ?? '';
  }

  const wanted = anchorOf(after);
  if (anchor !== wanted) changes.push({ kind: 'today', list, after: wanted });
  return changes;
}
