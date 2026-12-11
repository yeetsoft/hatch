/* The sample is typed against `types.ts` so a change to the API's shape fails
   the build. `tsconfig.app.json` is not strict, so the build alone would let an
   `any` or a cast hide a mismatch. This reads the sample's own sources and
   fails on the ways round: an `any`, a suppressed error, or a cast other than
   `as const`.

   It reads the folder's sources with comments and the insides of strings
   blanked out, so prose that says "as a sentence" is not a cast. The tests
   beside the sample are not read: they are not the sample, and they name the
   very patterns they look for. */

import { describe, expect, it } from 'vitest';
import { codeOnly } from '../codeOnly';

const sources = import.meta.glob<string>('./*.ts', { query: '?raw', import: 'default', eager: true });

/** An import or an export list may rename with `as`. That is a name, not a cast. */
function withoutRenames(code: string): string {
  return code
    .replace(/^\s*import\b[^;]*;/gm, '')
    .replace(/^\s*export\s+(?:type\s+)?(?:\{[^}]*\}|\*)\s*(?:as\s+\w+\s*)?(?:from\s*[^;]*)?;/gm, '');
}

const ANY_PATTERNS: [string, RegExp][] = [
  ['an any annotation', /:\s*any\b/],
  ['a cast to any', /\bas\s+any\b/],
  ['an any assertion', /<any\s*>/],
  ['an any type argument', /[<,]\s*any\s*[>,]/],
  ['an any array', /\bany\s*\[\]/],
  ['a cast that is not as const', /\bas\s+(?!const\b)[\w{[(]/],
];

const DIRECTIVES: [string, RegExp][] = [
  ['a ts-ignore', /@ts-ignore/],
  ['a ts-expect-error', /@ts-expect-error/],
  ['a ts-nocheck', /@ts-nocheck/],
];

/** What is wrong with one source file, as reasons; empty means clean. */
function problems(source: string): string[] {
  const code = withoutRenames(codeOnly(source));
  return [
    ...ANY_PATTERNS.filter(([, pattern]) => pattern.test(code)).map(([name]) => name),
    ...DIRECTIVES.filter(([, pattern]) => pattern.test(source)).map(([name]) => name),
  ];
}

describe('the sample sources', () => {
  const files = Object.entries(sources).filter(([path]) => !path.endsWith('.test.ts'));

  it('are read, all of them', () => {
    const names = files.map(([path]) => path.replace('./', ''));
    for (const expected of ['index.ts', 'build.ts', 'time.ts', 'issues.ts', 'activity.ts', 'runners.ts', 'work-log.ts', 'extras.ts', 'people.ts', 'project.ts']) {
      expect(names).toContain(expected);
    }
  });

  it.each(files)('%s has no any, no cast and no suppressed error', (_path, source) => {
    expect(problems(source)).toEqual([]);
  });

  it('keeps each file to about four hundred lines', () => {
    for (const [path, source] of files) expect(source.split('\n').length, path).toBeLessThan(420);
  });
});

describe('the scan', () => {
  it.each([
    ['an any annotation', 'const a: any = 1;'],
    ['a cast to any', 'const a = value as any;'],
    ['an any assertion', 'const a = <any>value;'],
    ['an any type argument', 'const a: Record<string, any> = {};'],
    ['an any array', 'function f(items: any[]) {}'],
    ['a cast to another type', 'const a = value as Issue;'],
    ['a cast to an object type', 'const a = value as { key: string };'],
    ['a ts-ignore', '// @ts-ignore\nconst a = 1;'],
    ['a ts-expect-error', '/* @ts-expect-error */\nconst a = 1;'],
    ['a cast inside a template expression', 'const a = `x ${value as Issue}`;'],
  ])('fails on %s', (_name, source) => {
    expect(problems(source).length).toBeGreaterThan(0);
  });

  it.each([
    ['as const', 'const a = { b: 1 } as const;'],
    ['prose in a comment', '// Written as a sentence, as any reader would.\nconst a = 1;'],
    ['prose in a block comment', '/* a note: any value as a string */\nconst a = 1;'],
    ['prose in a string', "const a = 'as any thing you like';"],
    ['prose in a template', 'const a = `as any ${1} as a rule`;'],
    ['an import rename', "import { thing as other } from './thing';"],
    ['an export rename', "export { thing as other } from './thing';"],
    ['a multi-line import rename', "import type {\n  Thing as Other,\n} from './thing';"],
  ])('lets %s through', (_name, source) => {
    expect(problems(source)).toEqual([]);
  });
});
