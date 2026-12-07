import { avatarColorFor } from '../lib/avatarColor';
import { initialOf } from '../lib/initialOf';

export interface AvatarProps {
  name: string;
  /** Draws the name beside the circle, for a row that shows who asked. Left out, the name is screen-reader only. */
  showName?: boolean;
  /** A smaller circle, for a row beside its own text rather than the masthead. */
  small?: boolean;
}

/**
 * A person's initial in a coloured circle, with the whole name beside it. The
 * circle is decoration: the name is what says who, read aloud always and
 * shown too where `showName` asks for it.
 */
export function Avatar({ name, showName, small }: AvatarProps) {
  return (
    <>
      <span className={small ? 'peck-avatar peck-avatar--small' : 'peck-avatar'} aria-hidden="true" style={{ background: avatarColorFor(name) }}>
        {initialOf(name)}
      </span>
      <span className={showName ? 'peck-avatar-name' : 'peck-name'}>{name}</span>
    </>
  );
}
