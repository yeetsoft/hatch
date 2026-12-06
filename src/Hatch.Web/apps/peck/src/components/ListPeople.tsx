import { avatarColorFor } from '../lib/avatarColor';
import { initialOf } from '../lib/initialOf';
import type { ShownList } from '../keep';
import { AvatarButton } from './AvatarButton';

/** How many avatars the masthead draws before the rest are a count. */
export const MOST_SHOWN = 3;

type Member = ShownList['full']['members'][number];

/**
 * Who is shown, and how many are left over. The person's own avatar is first,
 * found by name as `keep.owner()` is everywhere else; the rest follow in member
 * order. At most `MOST_SHOWN` are drawn, the others as a count.
 */
export function peopleShown(members: readonly Pick<Member, 'name'>[], ownerName: string | undefined): { own: string | undefined; others: string[]; more: number } {
  const ownAt = ownerName === undefined ? -1 : members.findIndex((member) => member.name === ownerName);
  const own = ownerName;
  const rest = members.filter((_, at) => at !== ownAt).map((member) => member.name);
  const room = MOST_SHOWN - (own === undefined ? 0 : 1);
  return { own, others: rest.slice(0, room), more: Math.max(0, rest.length - room) };
}

/**
 * The list's people as overlapping avatars at the right of the masthead. The
 * person's own is the button that opens the sign-out sheet; the others are
 * only drawn. The group is labelled with every name, so a screen reader hears
 * who is in the list whatever the three on show are.
 */
export function ListPeople({ members, ownerName }: { members: readonly Pick<Member, 'name'>[]; ownerName: string | undefined }) {
  const { own, others, more } = peopleShown(members, ownerName);
  if (own === undefined && others.length === 0) return null;
  const everyone = [...(own === undefined ? [] : [own]), ...members.map((member) => member.name).filter((name) => name !== own)];

  return (
    <div className="peck-list-people" role="group" aria-label={`People in this list: ${everyone.join(', ')}`}>
      {own !== undefined && <AvatarButton name={own} />}
      {others.map((name, at) => (
        <span key={`${at}-${name}`} className="peck-avatar peck-list-person" aria-hidden="true" style={{ background: avatarColorFor(name) }}>
          {initialOf(name)}
        </span>
      ))}
      {more > 0 && (
        <span className="peck-list-people-more peck-count" aria-hidden="true">{`+${more}`}</span>
      )}
    </div>
  );
}
