/// <reference types="node" />
/* HA-3801's guard: a person opening the board downloads the code for the board,
   not for every page. Like `mermaidChunk.test.ts` this builds the real app once
   with Vite's JS API and reads the chunk graph the build produced, since what it
   holds is a property of the bundler's code-splitting and not of App.tsx's text.
   One stray static import of a page (the way `AssistantPanel` once imported
   `NoRunner` from `AssistantPage`) pulls that page, and everything under it, back
   into the main script, and nothing else would notice.

   `write: false` and `emptyOutDir: false`: the config's `outDir` is Hatch.Api's own
   wwwroot, which a test must never write to or empty. */
import { readdirSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { build } from 'vite';
import { beforeAll, describe, expect, it } from 'vitest';

interface Chunk {
  type: string;
  fileName: string;
  code: string;
  moduleIds: string[];
}

/** The most the main script may be before compression, in bytes. It was 3.7 MB
    before the pages were split; raise it only on purpose, and say why. */
const MAIN_SCRIPT_LIMIT = 1_500_000;

/** The pages that ride in the main script: the board and the issue page are what
    people open most, and the two routes below are what mount them. */
const IN_THE_MAIN_SCRIPT = ['BoardPage', 'IssuePage', 'HomeRoute', 'IssueRoute'];

const pagesDir = fileURLToPath(new URL('../pages/', import.meta.url));
const indexHtmlPath = fileURLToPath(new URL('../../index.html', import.meta.url));

let cached: Promise<Chunk> | null = null;

function built(): Promise<Chunk> {
  cached ??= build({
    configFile: fileURLToPath(new URL('../../vite.config.ts', import.meta.url)),
    logLevel: 'silent',
    build: { write: false, emptyOutDir: false, rolldownOptions: { input: { main: indexHtmlPath } } },
  }).then((result) => {
    const { output } = result as { output: Chunk[] };
    const entry = output.find((item) => item.type === 'chunk' && item.moduleIds.some((id) => id.endsWith('src/main.tsx')));
    if (!entry) throw new Error('no output chunk has src/main.tsx among its modules');
    return entry;
  });
  return cached;
}

/* A build of the whole app is slower than vitest's default 5 seconds on a loaded
   machine, so it runs in a hook sized for a build. */
const BUILD_TIMEOUT_MS = 120_000;

const lazyPageModules = () =>
  readdirSync(pagesDir)
    .filter((name) => name.endsWith('.tsx') && !name.endsWith('.test.tsx'))
    .map((name) => name.replace(/\.tsx$/, ''))
    .filter((name) => !IN_THE_MAIN_SCRIPT.includes(name));

describe('the main script', () => {
  beforeAll(() => built().then(() => undefined), BUILD_TIMEOUT_MS);

  it(`is under ${MAIN_SCRIPT_LIMIT} bytes before compression`, async () => {
    const entry = await built();
    expect(Buffer.byteLength(entry.code)).toBeLessThan(MAIN_SCRIPT_LIMIT);
  });

  it('carries the board and the issue page', async () => {
    const entry = await built();
    for (const page of ['BoardPage', 'IssuePage']) {
      expect(entry.moduleIds.some((id) => id.endsWith(`src/pages/${page}.tsx`))).toBe(true);
    }
  });

  it('carries no other page, so each is a chunk of its own', async () => {
    const entry = await built();
    const pages = lazyPageModules();
    expect(pages.length).toBeGreaterThan(20);
    const inEntry = pages.filter((page) => entry.moduleIds.some((id) => id.endsWith(`src/pages/${page}.tsx`)));
    expect(inEntry).toEqual([]);
  });

  it('does not carry the docs markdown', async () => {
    const entry = await built();
    expect(entry.moduleIds.some((id) => id.endsWith('src/lib/docs.ts'))).toBe(false);
    expect(entry.moduleIds.some((id) => id.includes('.md'))).toBe(false);
  });
});
