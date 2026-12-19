import { describe, expect, it } from 'vitest';
import type { ChatChannel, ChatRoom, ChatWorkspace } from '../types';
import { byName, sortChannels, sortRooms, sortWorkspaces } from './chatOrder';

const workspace = (id: number, name: string): ChatWorkspace =>
  ({ id, provider: 'slack', externalId: `T${id}`, name }) as ChatWorkspace;
const room = (id: number, channelName: string): ChatRoom => ({ id, channelName }) as ChatRoom;
const channel = (id: string, name: string): ChatChannel => ({ id, name, isPrivate: false, isMember: true });

describe('byName', () => {
  it('drops one leading #', () => {
    expect(byName('#general')).toBe('general');
    expect(byName('##odd')).toBe('#odd');
    expect(byName('general')).toBe('general');
  });
});

describe('sortWorkspaces', () => {
  it('orders by name, ignoring case', () => {
    const names = sortWorkspaces([workspace(1, 'Zeta'), workspace(2, 'alpha'), workspace(3, 'Beta')]).map((w) => w.name);
    expect(names).toEqual(['alpha', 'Beta', 'Zeta']);
  });

  it('breaks a tie on id', () => {
    const ids = sortWorkspaces([workspace(9, 'Same'), workspace(2, 'same'), workspace(5, 'SAME')]).map((w) => w.id);
    expect(ids).toEqual([2, 5, 9]);
  });

  it('leaves its input alone', () => {
    const input = [workspace(1, 'Zeta'), workspace(2, 'alpha')];
    const out = sortWorkspaces(input);
    expect(out).not.toBe(input);
    expect(input.map((w) => w.id)).toEqual([1, 2]);
  });

  it('takes an empty list', () => {
    expect(sortWorkspaces([])).toEqual([]);
  });
});

describe('sortRooms', () => {
  it('orders by channel name, ignoring case and a leading #', () => {
    const names = sortRooms([room(1, '#Zeta'), room(2, 'alpha'), room(3, '#beta')]).map((r) => r.channelName);
    expect(names).toEqual(['alpha', '#beta', '#Zeta']);
  });

  it('breaks a tie on id', () => {
    expect(sortRooms([room(7, '#same'), room(3, 'same')]).map((r) => r.id)).toEqual([3, 7]);
  });

  it('leaves its input alone', () => {
    const input = [room(1, '#b'), room(2, '#a')];
    sortRooms(input);
    expect(input.map((r) => r.id)).toEqual([1, 2]);
  });

  it('takes an empty list', () => {
    expect(sortRooms([])).toEqual([]);
  });
});

describe('sortChannels', () => {
  it('orders by name, ignoring case and a leading #', () => {
    const names = sortChannels([channel('C1', 'general'), channel('C2', '#Announcements'), channel('C3', 'Leaders')]).map(
      (c) => c.name,
    );
    expect(names).toEqual(['#Announcements', 'general', 'Leaders']);
  });

  it('breaks a tie on id', () => {
    expect(sortChannels([channel('C9', 'same'), channel('C2', '#same')]).map((c) => c.id)).toEqual(['C2', 'C9']);
  });

  it('leaves its input alone', () => {
    const input = [channel('C1', 'b'), channel('C2', 'a')];
    sortChannels(input);
    expect(input.map((c) => c.id)).toEqual(['C1', 'C2']);
  });

  it('takes an empty list', () => {
    expect(sortChannels([])).toEqual([]);
  });
});
