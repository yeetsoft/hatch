import { useRef, useState } from 'react';
import { avatarColorFor } from '../lib/avatarColor';
import { initialOf } from '../lib/initialOf';
import { useFocusBack } from '../lib/useFocusBack';
import type { ShownList, TodoFull } from '../keep';
import { AvatarButton } from './AvatarButton';
import { PeopleSheet } from './PeopleSheet';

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
 * person's own is the button that opens the sign-out sheet. The others, and
 * their count, are the button that opens the sheet of the list's people; where
 * the owner is alone, a dashed "+" stands in their place, so an empty list can
 * still add somebody. The group is labelled with every name, so a screen reader
 * hears who is in the list whatever the three on show are.
 */
export function ListPeople({
  listKey,
  members,
  ownerName,
  isOwner,
  open,
}: {
  listKey: string;
  members: readonly Member[];
  ownerName: string | undefined;
  /** Whether the person is this list's owner: the one who may add and remove. */
  isOwner: boolean;
  /** The list's open todos, for the agent picker to count the outgoing agent's own among. */
  open: readonly Pick<TodoFull, 'assignee'>[];
}) {
  const [sheetOpen, setSheetOpen] = useState(false);
  const button = useRef<HTMLButtonElement>(null);
  useFocusBack(sheetOpen, button);

  const { own, others, more } = peopleShown(members, ownerName);
  if (own === undefined && others.length === 0) return null;
  const everyone = [...(own === undefined ? [] : [own]), ...members.map((member) => member.name).filter((name) => name !== own)];
  const alone = others.length === 0;
  // Nobody else to see, and nothing to add: no sheet to open.
  const sheet = !alone || isOwner;

  return (
    <div className="peck-list-people" role="group" aria-label={`People in this list: ${everyone.join(', ')}`}>
      {own !== undefined && <AvatarButton name={own} />}
      {sheet && (
        <button
          ref={button}
          type="button"
          className={alone ? 'peck-list-others peck-list-others--add' : 'peck-list-others'}
          aria-label={alone ? 'Add people to this list' : isOwner ? 'People in this list, and adding more' : 'People in this list'}
          aria-haspopup="dialog"
          onClick={() => setSheetOpen(true)}
        >
          {alone ? (
            <span className="peck-list-add" aria-hidden="true">
              +
            </span>
          ) : (
            <>
              {others.map((name, at) => (
                <span key={`${at}-${name}`} className="peck-avatar peck-list-person" aria-hidden="true" style={{ background: avatarColorFor(name) }}>
                  {initialOf(name)}
                </span>
              ))}
              {more > 0 && (
                <span className="peck-list-people-more peck-count" aria-hidden="true">{`+${more}`}</span>
              )}
            </>
          )}
        </button>
      )}
      {sheetOpen && <PeopleSheet listKey={listKey} members={members} ownName={ownerName} isOwner={isOwner} open={open} onClose={() => setSheetOpen(false)} />}
    </div>
  );
}
