/** The marks that ask for a name: who asked, and who does it (twice over). The arrow is U+2192. */
export const MARKS = ['@', '>', '→'] as const;
export type Mark = (typeof MARKS)[number];

/** The word a mark begins, around the caret: where it starts and ends in the line, and the letters typed after the mark up to the caret. */
export type MarkWord = { mark: Mark; typed: string; from: number; to: number };

const isSpace = (character: string) => /\s/u.test(character);

/**
 * The word under the caret, if it begins with a mark: the run of non-space
 * characters around the caret. `a@b` is no mark, since the mark is not where the
 * word begins, and a caret in front of the mark has typed nothing of it yet.
 */
export function markWord(line: string, caret: number): MarkWord | null {
  const at = Math.min(Math.max(caret, 0), line.length);
  let from = at;
  while (from > 0 && !isSpace(line[from - 1])) from -= 1;
  let to = at;
  while (to < line.length && !isSpace(line[to])) to += 1;

  const mark = MARKS.find((one) => line[from] === one);
  if (!mark || at <= from) return null;
  return { mark, typed: line.slice(from + 1, at), from, to };
}

/** The line with the word replaced by the whole name and one space, and where the caret goes: after that space. A space already following is not doubled. */
export function replaceWord(line: string, word: Pick<MarkWord, 'from' | 'to'>, name: string): { text: string; caret: number } {
  const rest = line.slice(word.to);
  const text = `${line.slice(0, word.from)}${name} ${rest.startsWith(' ') ? rest.slice(1) : rest}`;
  return { text, caret: word.from + name.length + 1 };
}
