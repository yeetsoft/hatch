/** The longest key Hatch takes, and the shortest. */
export const KEY_MOST = 6;
export const KEY_LEAST = 2;

const startOnALetter = (text: string): string => text.replace(/^[0-9]+/, '');

/**
 * A key for a new list, suggested from its name: the initials of its words,
 * or the first four characters of a single word, in capitals. Accents are
 * dropped and only letters and digits are kept, and the key starts on a letter,
 * as Hatch asks. Where nothing fit for a key is left, it is the empty string.
 */
export function suggestKey(name: string): string {
  const words = name
    .normalize('NFD')
    .replace(/\p{M}+/gu, '')
    // "Mary's" is one word, not two.
    .replace(/['’]/g, '')
    .toUpperCase()
    .split(/[^A-Z0-9]+/)
    .filter((word) => word !== '');

  if (words.length === 0) return '';

  if (words.length > 1) {
    const initials = startOnALetter(words.map((word) => word[0]).join('')).slice(0, KEY_MOST);
    if (initials.length >= KEY_LEAST) return initials;
  }

  const joined = startOnALetter(words.join('')).slice(0, 4);
  return joined.length >= KEY_LEAST ? joined : '';
}
