/* The reads `api/client.ts` makes, found by reading its source as text, so a
   read added to the client and missed by the backend is caught by the test
   that walks them. The client is not run: its source is the list.

   A read is a `fetchJson<...>(` call with no `method:` in it - the call runs
   to the next blank line, the next `export`, or the next call, whichever
   comes first - plus the one bare `fetch` of `/api/auth/me`. Its path is the
   literal up to the first `?`, with each `${...}` that follows a `/` made `x`
   and each other `${...}` dropped. */

import clientSource from '../../api/client.ts?raw';

const BACKTICK = '`';
const CALL = 'fetchJson<';

/** The index just past the `}` that closes the `${` whose body starts at `from`. Braces in nested templates balance. */
function endOfSubstitution(source: string, from: number): number {
  let depth = 1;
  let i = from;
  while (i < source.length && depth > 0) {
    if (source[i] === '{') depth += 1;
    else if (source[i] === '}') depth -= 1;
    i += 1;
  }
  return i;
}

/** The path a literal argument names, or null where the argument is not a literal. */
function pathOfArgument(source: string, from: number): string | null {
  let i = from;
  while (i < source.length && /\s/.test(source[i])) i += 1;
  const quote = source[i];
  if (quote !== "'" && quote !== BACKTICK) return null;
  i += 1;

  let path = '';
  while (i < source.length && source[i] !== quote && source[i] !== '?') {
    if (quote === BACKTICK && source[i] === '$' && source[i + 1] === '{') {
      if (path.endsWith('/')) path += 'x';
      i = endOfSubstitution(source, i + 2);
    } else {
      path += source[i];
      i += 1;
    }
  }
  return path;
}

/** Where a call's own text stops: a blank line, an `export`, or the next call. */
function endOfCall(source: string, from: number): number {
  const stops = [source.indexOf('\n\n', from), source.indexOf('\nexport ', from), source.indexOf(CALL, from)];
  const found = stops.filter((stop) => stop >= 0);
  return found.length === 0 ? source.length : Math.min(...found);
}

/** Every distinct path the client reads, in the order it first reads it. */
export function readPaths(source: string = clientSource): string[] {
  const paths: string[] = [];
  let at = source.indexOf(CALL);
  while (at >= 0) {
    const open = source.indexOf('>(', at);
    const isDefinition = source.slice(Math.max(0, at - 9), at) === 'function ';
    if (open >= 0 && !isDefinition) {
      const text = source.slice(at, endOfCall(source, open));
      const path = text.includes('method:') ? null : pathOfArgument(source, open + 2);
      if (path !== null && path.startsWith('/api/')) paths.push(path);
    }
    at = source.indexOf(CALL, at + CALL.length);
  }

  const bare = "fetch('/api/auth/me'";
  if (source.includes(bare)) paths.push('/api/auth/me');
  return [...new Set(paths)];
}
