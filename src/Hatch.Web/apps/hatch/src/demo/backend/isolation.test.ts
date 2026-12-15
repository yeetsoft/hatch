/* The demo is not part of the app. Nothing `main.tsx` imports, at any depth,
   may reach `demo/`: the backend would ship in the real build and replace the
   real `fetch` for nobody who asked.

   The walk follows relative `from`, `import` and `import()` specifiers over
   the app's sources, read as text. (`node:fs` is not in the app's types, so
   `import.meta.glob` does the reading.) */

import { describe, expect, it } from 'vitest';

const sources = import.meta.glob<string>('../../**/*.{ts,tsx}', { query: '?raw', import: 'default', eager: true });

/** Paths are held from the app's own folder, `src/`: `main.tsx`, `demo/backend/install.ts`. */
const fromRoot = (key: string): string => key.replace(/^\.\.\/\.\.\//, '');

const SPECIFIER = /(?:\bfrom\s*|\bimport\s*\(?\s*)['"](\.{1,2}\/[^'"]*)['"]/g;

/** `a/b/../c` as `a/c`. */
function normalise(path: string): string {
  const out: string[] = [];
  for (const part of path.split('/')) {
    if (part === '..') out.pop();
    else if (part !== '.' && part !== '') out.push(part);
  }
  return out.join('/');
}

/** The key under which `specifier`, written in `from`, is held in `sources`. */
function resolve(from: string, specifier: string, held: Set<string>): string | null {
  const folder = from.includes('/') ? from.slice(0, from.lastIndexOf('/')) : '';
  const base = normalise(`${folder}/${specifier}`);
  const bare = base.replace(/\?.*$/, '');
  for (const candidate of [bare, `${bare}.ts`, `${bare}.tsx`, `${bare}/index.ts`, `${bare}/index.tsx`]) {
    if (held.has(candidate)) return candidate;
  }
  return null;
}

function reachedFrom(entry: string): string[] {
  const held = new Set(Object.keys(sources).map(fromRoot));
  const text = new Map(Object.entries(sources).map(([path, source]) => [fromRoot(path), source]));
  const seen = new Set<string>();
  const queue = [entry];
  while (queue.length > 0) {
    const file = queue.pop();
    if (file === undefined || seen.has(file)) continue;
    seen.add(file);
    for (const match of (text.get(file) ?? '').matchAll(SPECIFIER)) {
      const next = resolve(file, match[1], held);
      if (next !== null) queue.push(next);
    }
  }
  return [...seen];
}

describe('what main.tsx imports', () => {
  const reached = reachedFrom('main.tsx');

  it('is a good many files, so the walk is not empty', () => {
    expect(reached.length).toBeGreaterThanOrEqual(50);
    expect(reached).toContain('App.tsx');
  });

  it('never includes anything under demo/', () => {
    expect(reached.filter((path) => path.startsWith('demo/'))).toEqual([]);
  });
});
