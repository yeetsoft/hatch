import type { Stranger } from '../keep';

/** What the two choices need of `keep`. */
export type StrangerKeep = {
  clearForNewPerson(): Promise<boolean>;
  signOutForOwner(): Promise<boolean>;
};

/** `done` is the page leaving or loading again; `failed` leaves the block up to choose again. */
export type Chose = 'done' | 'failed';

/**
 * "Clear them and carry on": the owner's lists and their unsent changes go, and
 * the page loads again as the person who signed in.
 */
export async function clearAndCarryOn(keep: StrangerKeep, reload: () => void): Promise<Chose> {
  if (!(await keep.clearForNewPerson())) return 'failed';
  reload();
  return 'done';
}

/**
 * "Sign out so Mary can sign in": Hatch is told, nothing on the phone is
 * touched, and the page goes to sign in. Where Hatch cannot be told, the
 * person is still signed in as somebody else, so nothing moves.
 */
export async function signOutForOwner(keep: StrangerKeep, leave: () => void): Promise<Chose> {
  if (!(await keep.signOutForOwner())) return 'failed';
  leave();
  return 'done';
}

const ones = (count: number, owner: string) => (count === 1 ? `One of ${owner}’s changes was never sent.` : `${count} of ${owner}’s changes were never sent.`);

/** What the block says, apart from its buttons. */
export function strangerWords(stranger: Stranger): { title: string; lines: string[]; clear: string; signOut: string } {
  const { owner, now, unsent } = stranger;
  const lines = [`This phone holds ${owner.name}’s lists. You are signed in as ${now.name}.`];
  if (unsent > 0) lines.push(ones(unsent, owner.name));
  lines.push('Peck shows none of it and sends none of it under another name.');
  return {
    title: `These lists are ${owner.name}’s`,
    lines,
    clear: 'Clear them and carry on',
    signOut: `Sign out so ${owner.name} can sign in`,
  };
}
