import { readdirSync, readFileSync } from 'node:fs';
import { dirname, join, relative, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';

/**
 * Peck's screens read the phone's copy and are told when it changes; they never
 * ask Hatch or open the database themselves. `keep/` is the one place that does,
 * so a file anywhere else in `src` that reaches for the network, the database or
 * the line between windows is the mistake this refuses.
 */

const KEEP = dirname(fileURLToPath(import.meta.url));
const SRC = dirname(KEEP);

const FORBIDDEN = ['fetch(', 'XMLHttpRequest', 'sendBeacon', 'EventSource', 'indexedDB', 'IDBDatabase', 'IDBFactory', 'BroadcastChannel'];

const sources = (): string[] =>
  readdirSync(SRC, { recursive: true, encoding: 'utf8' })
    .filter((path) => /\.tsx?$/.test(path))
    .map((path) => join(SRC, path));

const outsideKeep = (file: string) => !file.startsWith(KEEP + sep) && !/\.test\.[tj]sx?$/.test(file);

const reaches = (file: string): string[] => {
  const text = readFileSync(file, 'utf8');
  return FORBIDDEN.filter((word) => text.includes(word));
};

describe('who may call Hatch or write to the database', () => {
  it('finds Peck’s sources, so the check below is not an empty one', () => {
    const files = sources().filter(outsideKeep);

    expect(files.length).toBeGreaterThan(3);
    expect(files.map((file) => relative(SRC, file).split(sep).join('/'))).toContain('App.tsx');
  });

  it('is a file of keep/ that does each, so a file elsewhere that did would be found', () => {
    expect(reaches(join(KEEP, 'api.ts'))).toContain('fetch(');
    expect(reaches(join(KEEP, 'db.ts'))).toContain('IDBDatabase');
    expect(reaches(join(KEEP, 'index.ts'))).toContain('BroadcastChannel');
  });

  it.each(sources().filter(outsideKeep).map((file) => [relative(SRC, file).split(sep).join('/'), file] as const))(
    '%s leaves the network and the database to keep/',
    (name, file) => {
      expect(
        reaches(file),
        `src/${name} reaches past keep/. Read and change the phone's copy through keep/; only keep/ calls Hatch or opens the database.`,
      ).toEqual([]);
    },
  );
});
