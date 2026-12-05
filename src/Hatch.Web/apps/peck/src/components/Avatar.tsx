import { avatarColorFor } from '../lib/avatarColor';
import { initialOf } from '../lib/initialOf';

export interface AvatarProps {
  name: string;
}

/**
 * A person's initial in a coloured circle, with the whole name beside it for a
 * screen reader. The circle is decoration: the name is what says who.
 */
export function Avatar({ name }: AvatarProps) {
  return (
    <>
      <span className="peck-avatar" aria-hidden="true" style={{ background: avatarColorFor(name) }}>
        {initialOf(name)}
      </span>
      <span className="peck-name">{name}</span>
    </>
  );
}
