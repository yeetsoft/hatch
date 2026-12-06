import type { Announcements, UniqueIdentifier } from '@dnd-kit/core';
import { arrayMove } from '@dnd-kit/sortable';
import { LINE_ID } from './rankDrop';

/**
 * Where `id` stands in `order`, as a screen reader hears it: "3 of 9, before
 * the line" for a row, or "4 todos above it" for the line itself. The line is
 * never counted among the rows.
 */
export function standing(order: readonly string[], id: string): string {
  const rows = order.filter((one) => one !== LINE_ID);
  if (id === LINE_ID) {
    const above = order.indexOf(LINE_ID);
    return `${above} ${above === 1 ? 'todo' : 'todos'} above it`;
  }
  const side = order.indexOf(id) < order.indexOf(LINE_ID) ? 'before' : 'after';
  return `${rows.indexOf(id) + 1} of ${rows.length}, ${side} the line`;
}

/** The order after `id` is let go over `over`, or where it was where it is over nothing. */
export function movedTo(order: string[], id: string, over: string | undefined): string[] {
  const from = order.indexOf(id);
  const to = over === undefined ? from : order.indexOf(over);
  return from < 0 || to < 0 ? order : arrayMove(order, from, to);
}

/** The words a screen reader hears while a row is lifted, moved, dropped or put back. */
export function announcementsFor(order: string[], titleOf: (id: string) => string): Announcements {
  /* dnd-kit says a row is over itself the moment it is lifted, which would speak over "Picked up" before it is heard. */
  let lifted = false;
  const say = (verb: string, id: UniqueIdentifier, over: UniqueIdentifier | undefined, held: boolean) => {
    const now = held ? movedTo(order, String(id), over === undefined ? undefined : String(over)) : order;
    const title = String(id) === LINE_ID ? 'Today’s line' : titleOf(String(id));
    return `${verb} ${title}, ${standing(now, String(id))}.`;
  };
  return {
    onDragStart: ({ active }) => {
      lifted = true;
      return say('Picked up', active.id, undefined, false);
    },
    onDragOver: ({ active, over }) => {
      const first = lifted;
      lifted = false;
      return first && over?.id === active.id ? undefined : say('Moved', active.id, over?.id, true);
    },
    onDragEnd: ({ active, over }) => say('Dropped', active.id, over?.id, true),
    onDragCancel: ({ active }) => say('Put back', active.id, undefined, false),
  };
}
