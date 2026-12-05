/* Reads peck.css as text, for the tests that hold it to the look. Only tests
   import this: nothing in the built page does. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';

/** peck.css with its comments taken out. */
export const css = readFileSync(new URL('../peck.css', import.meta.url), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');

/** The custom properties declared inside the block that follows `opener`, brace-matched. */
export function blockAfter(source: string, opener: RegExp): Record<string, string> {
  const start = opener.exec(source);
  if (!start) throw new Error(`no block opens with ${opener}`);

  let depth = 1;
  let at = start.index + start[0].length;
  const from = at;
  while (depth > 0 && at < source.length) {
    if (source[at] === '{') depth += 1;
    if (source[at] === '}') depth -= 1;
    at += 1;
  }

  const declarations: Record<string, string> = {};
  for (const statement of source.slice(from, at - 1).split(';')) {
    const colon = statement.indexOf(':');
    if (colon === -1) continue;
    const name = statement.slice(0, colon).trim();
    if (name.startsWith('--')) declarations[name] = statement.slice(colon + 1).trim().replace(/\s+/g, ' ');
  }
  return declarations;
}

/** The tokens of the bare `:root`: light. */
export const light = blockAfter(css, /^:root\s*\{/m);

/** The tokens of the dark block, which follows the device. */
export const dark = blockAfter(css, /@media \(prefers-color-scheme: dark\)\s*\{\s*:root\s*\{/);
