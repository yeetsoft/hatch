/**
 * The colours an avatar can wear. White text clears 4.5:1 on every one, and
 * none is Peck's orange: an avatar that matched the accent would read as a
 * button, and as the masthead it sits on.
 */
export const AVATAR_PALETTE = ['#1f6f60', '#a73a74', '#6246c0', '#2a5fa8', '#5b6770'] as const;

/** The same name always gets the same colour, on every device. */
export function avatarColorFor(name: string): string {
  // FNV-1a over UTF-16 code units: small, stable, and spread well enough for a
  // palette of five.
  let hash = 0x811c9dc5;
  for (let at = 0; at < name.length; at += 1) {
    hash ^= name.charCodeAt(at);
    hash = Math.imul(hash, 0x01000193) >>> 0;
  }
  return AVATAR_PALETTE[hash % AVATAR_PALETTE.length];
}
