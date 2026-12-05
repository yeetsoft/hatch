import { readdirSync, readFileSync } from 'node:fs';
import { dirname, join, relative, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';

/**
 * Peck's database is named in one place, `@hatch/ui/peckPhone`. A file that
 * opens or deletes it under a literal of its own would drift from that name
 * the day it changes, and the board's sign-out would clear nothing.
 */

const APPS = join(dirname(fileURLToPath(import.meta.url)), '..', '..', '..');

/** An open or a delete of a database written `'peck'`; a bare `'peck'` is legitimate elsewhere. */
const OPENS_BY_LITERAL = /\b(open|deleteDatabase)\(\s*['"`]peck['"`]/;

/** A name of the app's own: `DB_NAME` alone, not `PECK_DB_NAME`. */
const OWN_NAME = /\bDB_NAME\b/;

const sources = (): string[] =>
  readdirSync(APPS, { recursive: true, encoding: 'utf8' })
    .filter((path) => !path.split(sep).includes('node_modules') && !path.split(sep).includes('dist'))
    .filter((path) => /^[^/\\]+[/\\]src[/\\].*\.tsx?$/.test(path) && !/\.test\.[tj]sx?$/.test(path))
    .map((path) => join(APPS, path));

const label = (file: string) => relative(APPS, file).split(sep).join('/');

describe('the name of Peck’s database', () => {
  it('matches a call that opens or deletes it by the literal', () => {
    expect(OPENS_BY_LITERAL.test("factory.open('peck', 3)")).toBe(true);
    expect(OPENS_BY_LITERAL.test('indexedDB.deleteDatabase("peck")')).toBe(true);
    expect(OPENS_BY_LITERAL.test('factory.open(PECK_DB_NAME, 3)')).toBe(false);
    expect(OPENS_BY_LITERAL.test("const app = 'peck';")).toBe(false);
  });

  it('matches a name of the app’s own, and not the shared one', () => {
    expect(OWN_NAME.test("export const DB_NAME = 'peck';")).toBe(true);
    expect(OWN_NAME.test('import { PECK_DB_NAME } from')).toBe(false);
  });

  it('finds both apps’ sources, so the check below is not an empty one', () => {
    const files = sources().map(label);

    expect(files).toContain('peck/src/keep/db.ts');
    expect(files).toContain('hatch/src/components/NavLocalPerson.tsx');
  });

  it.each(sources().map((file) => [label(file), file] as const))(
    '%s does not open or delete it by a literal, or keep a name of its own',
    (name, file) => {
      const text = readFileSync(file, 'utf8');

      expect(text, `${name} opens or deletes Peck's database by a literal. Import PECK_DB_NAME from '@hatch/ui/peckPhone'.`).not.toMatch(OPENS_BY_LITERAL);
      expect(text, `${name} keeps a DB_NAME of its own. Import PECK_DB_NAME from '@hatch/ui/peckPhone'.`).not.toMatch(OWN_NAME);
    },
  );
});
