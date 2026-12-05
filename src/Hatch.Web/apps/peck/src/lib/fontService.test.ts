/* Peck's look ships with Peck: its two typefaces come from fontsource, never a
   font service, and none of Hatch's own look - its blue, its Manrope - reaches
   the page. Reads index.html directly, and builds the real app in memory to
   read the CSS the build produced, as apps/hatch's editorChunk test builds its
   own. `write: false` and `emptyOutDir: false` matter: the config's outDir is
   Hatch.Api's own wwwroot, and a test must never write to it, let alone empty
   it. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { build } from 'vite';
import { beforeAll, describe, expect, it } from 'vitest';

const html = readFileSync(new URL('../../index.html', import.meta.url), 'utf8');

const REFUSED: [string, RegExp][] = [
  ['Google Fonts', /fonts\.googleapis\.com/i],
  ['Google Fonts files', /fonts\.gstatic\.com/i],
  ["Hatch's light blue", /#0066cc/i],
  ["Hatch's dark blue", /#66b3ff/i],
  ['Manrope', /manrope/i],
];

let builtCss = '';
let fontFiles: string[] = [];

beforeAll(async () => {
  const result = await build({
    configFile: fileURLToPath(new URL('../../vite.config.ts', import.meta.url)),
    logLevel: 'silent',
    build: { write: false, emptyOutDir: false },
  });
  const { output } = result as { output: { type: string; fileName: string; source?: string | Uint8Array }[] };
  builtCss = output
    .filter((item) => item.type === 'asset' && item.fileName.endsWith('.css'))
    .map((item) => String(item.source))
    .join('\n');
  fontFiles = output.filter((item) => /\.woff2?$/.test(item.fileName)).map((item) => item.fileName);
}, 60_000);

describe("Peck's index.html", () => {
  for (const [what, pattern] of REFUSED) {
    it(`does not name ${what}`, () => {
      expect(html).not.toMatch(pattern);
    });
  }
});

describe("Peck's built CSS", () => {
  it('was read', () => {
    expect(builtCss).toContain('.peck-masthead');
  });

  for (const [what, pattern] of REFUSED) {
    it(`does not name ${what}`, () => {
      expect(builtCss).not.toMatch(pattern);
    });
  }

  it('fetches nothing from another host', () => {
    expect(builtCss).not.toMatch(/url\(\s*["']?(?:https?:)?\/\//i);
  });

  it('declares Bricolage Grotesque and IBM Plex Mono, and ships their files', () => {
    expect(builtCss).toContain("font-family:Bricolage Grotesque Variable");
    expect(builtCss).toContain("font-family:IBM Plex Mono");
    expect(fontFiles.some((file) => /bricolage-grotesque/.test(file))).toBe(true);
    expect(fontFiles.some((file) => /ibm-plex-mono/.test(file))).toBe(true);
  });

  it('ships only the Plex Mono weight the look uses', () => {
    expect(fontFiles.filter((file) => /ibm-plex-mono/.test(file) && !/-500-/.test(file))).toEqual([]);
  });
});
