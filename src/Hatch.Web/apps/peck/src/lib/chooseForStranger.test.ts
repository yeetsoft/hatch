import { describe, expect, it, vi } from 'vitest';
import type { Stranger } from '../keep';
import { clearAndCarryOn, signOutForOwner, strangerWords } from './chooseForStranger';

const stranger = (unsent: number): Stranger => ({ owner: { kind: 'person', name: 'Mary' }, now: { kind: 'person', name: 'Susan' }, unsent });

describe('clear them and carry on', () => {
  it('clears the phone, then loads the page again', async () => {
    const keep = { clearForNewPerson: vi.fn(async () => true), signOutForOwner: vi.fn(async () => true) };
    const reload = vi.fn();

    expect(await clearAndCarryOn(keep, reload)).toBe('done');

    expect(keep.clearForNewPerson).toHaveBeenCalledOnce();
    expect(keep.signOutForOwner).not.toHaveBeenCalled();
    expect(reload).toHaveBeenCalledOnce();
  });

  it('stays where the database would not go, so the person can choose again', async () => {
    const keep = { clearForNewPerson: vi.fn(async () => false), signOutForOwner: vi.fn(async () => true) };
    const reload = vi.fn();

    expect(await clearAndCarryOn(keep, reload)).toBe('failed');

    expect(reload).not.toHaveBeenCalled();
  });
});

describe('sign out so the first person can sign in', () => {
  it('signs out of Hatch only, then goes to sign in', async () => {
    const keep = { clearForNewPerson: vi.fn(async () => true), signOutForOwner: vi.fn(async () => true) };
    const leave = vi.fn();

    expect(await signOutForOwner(keep, leave)).toBe('done');

    expect(keep.signOutForOwner).toHaveBeenCalledOnce();
    expect(keep.clearForNewPerson).not.toHaveBeenCalled();
    expect(leave).toHaveBeenCalledOnce();
  });

  it('stays where Hatch could not be told, so the block shows again', async () => {
    const keep = { clearForNewPerson: vi.fn(async () => true), signOutForOwner: vi.fn(async () => false) };
    const leave = vi.fn();

    expect(await signOutForOwner(keep, leave)).toBe('failed');

    expect(leave).not.toHaveBeenCalled();
  });
});

describe('what the block says', () => {
  it('names whose lists the phone holds, who is here, and how many changes were never sent', () => {
    const words = strangerWords(stranger(6));

    expect(words.title).toBe('These lists are Mary’s');
    expect(words.lines).toEqual([
      'This phone holds Mary’s lists. You are signed in as Susan.',
      '6 of Mary’s changes were never sent.',
      'Peck shows none of it and sends none of it under another name.',
    ]);
    expect(words.clear).toBe('Clear them and carry on');
    expect(words.signOut).toBe('Sign out so Mary can sign in');
  });

  it('says one change in the singular, and says nothing of changes where none were left', () => {
    expect(strangerWords(stranger(1)).lines[1]).toBe('One of Mary’s changes was never sent.');
    expect(strangerWords(stranger(0)).lines.join(' ')).not.toContain('never sent.');
    expect(strangerWords(stranger(0)).lines).toHaveLength(2);
  });
});
