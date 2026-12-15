/* The backend is typed against `types.ts`, so a change to the API's shape
   fails the build. `tsconfig.app.json` is not strict, so the build alone would
   let an `any` or a cast hide a mismatch. This reads the backend's own sources
   and fails on the ways round, as the sample's does for the sample: an `any`, a
   suppressed error, or a cast other than `as const`. The tests are not read:
   they name the very patterns they look for. */

import { describe, expect, it } from 'vitest';
import { codeOnly } from '../codeOnly';

const sources = import.meta.glob<string>('./**/*.ts', { query: '?raw', import: 'default', eager: true });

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

function problems(source: string): string[] {
  const code = withoutRenames(codeOnly(source));
  return [
    ...ANY_PATTERNS.filter(([, pattern]) => pattern.test(code)).map(([name]) => name),
    ...DIRECTIVES.filter(([, pattern]) => pattern.test(source)).map(([name]) => name),
  ];
}

describe('the backend sources', () => {
  const files = Object.entries(sources).filter(([path]) => !path.endsWith('.test.ts'));

  it('are read, all of them', () => {
    const names = files.map(([path]) => path.replace('./', ''));
    for (const expected of ['install.ts', 'router.ts', 'routes.ts', 'state.ts', 'cards.ts', 'reads/issues.ts', 'reads/board.ts', 'reads/runners.ts', 'writes/body.ts', 'writes/capabilities.ts', 'writes/comments.ts', 'writes/issues.ts', 'writes/todos.ts']) {
      expect(names).toContain(expected);
    }
  });

  it.each(files)('%s has no any, no cast and no suppressed error', (_path, source) => {
    expect(problems(source)).toEqual([]);
  });

  it('catches what it is meant to', () => {
    for (const bad of ['const a: any = 1;', 'const a = value as Issue;', '// @ts-ignore\nconst a = 1;']) {
      expect(problems(bad).length, bad).toBeGreaterThan(0);
    }
    expect(problems('const a = { b: 1 } as const;\n// as a sentence, as any reader would')).toEqual([]);
  });
});
