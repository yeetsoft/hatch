import type { ChatChannel, ChatRoom, ChatWorkspace } from '../types';

/** A name as it is compared: one leading `#` dropped, so `#general` sorts as `general`. */
export function byName(name: string): string {
  return name.startsWith('#') ? name.slice(1) : name;
}

const compare = (a: string, b: string): number => a.localeCompare(b, undefined, { sensitivity: 'base' });

/** The workspaces by name, ignoring case. Ties break on id so the order is total.
    A copy: the list as the server sent it is left alone. */
export function sortWorkspaces(workspaces: readonly ChatWorkspace[]): ChatWorkspace[] {
  return [...workspaces].sort((a, b) => compare(a.name, b.name) || a.id - b.id);
}

/** The rooms by channel name, ignoring case and a leading `#`. Ties break on id. */
export function sortRooms(rooms: readonly ChatRoom[]): ChatRoom[] {
  return [...rooms].sort((a, b) => compare(byName(a.channelName), byName(b.channelName)) || a.id - b.id);
}

/** The channels by name, ignoring case and a leading `#`. Ties break on id. */
export function sortChannels(channels: readonly ChatChannel[]): ChatChannel[] {
  return [...channels].sort((a, b) => compare(byName(a.name), byName(b.name)) || a.id.localeCompare(b.id));
}
