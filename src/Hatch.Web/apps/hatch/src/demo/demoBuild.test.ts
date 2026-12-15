/// <reference types="node" />
/* Two builds, read from Vite's JS API with `write: false` (as lib/editorChunk.test.ts
   does, for the same reason: `emptyOutDir: false` and nothing written, since the
   real config's outDir is Hatch.Api's own wwwroot).

   One is the real app, which must hold none of the demo. The other is the demo's
   config under a sub-path, which must hold only files of its own, all of them
   under that path. Each is built once and shared. */
import { fileURLToPath } from 'node:url';
import { build, type InlineConfig } from 'vite';
import { describe, expect, it } from 'vitest';
import { demoConfig, normaliseBase } from '../../vite.demo.config';

interface Output {
  type: 'chunk' | 'asset';
  fileName: string;
  moduleIds?: string[];
  code?: string;
  source?: string | Uint8Array;
}

const BASE = '/hatch/demo/';
const realConfig = fileURLToPath(new URL('../../vite.config.ts', import.meta.url));
const BANNER = 'Nothing you do here is saved';

async function built(config: InlineConfig): Promise<Output[]> {
  const result = (await build({ ...config, logLevel: 'silent' })) as { output: Output[] };
  return result.output;
}

const text = (item: Output): string =>
  item.type === 'chunk' ? (item.code ?? '') : typeof item.source === 'string' ? item.source : new TextDecoder().decode(item.source);

let real: Promise<Output[]> | null = null;
const realBuild = () =>
  (real ??= built({ configFile: realConfig, build: { write: false, emptyOutDir: false } }));

let demo: Promise<Output[]> | null = null;
const demoBuild = () =>
  (demo ??= built({
    configFile: false,
    ...demoConfig({ base: BASE }),
    build: { ...demoConfig({ base: BASE }).build, write: false, emptyOutDir: false },
  }));

const named = (output: Output[], fileName: string): Output => {
  const found = output.find((item) => item.fileName === fileName);
  if (!found) throw new Error(`no output named ${fileName}`);
  return found;
};

describe('the real build', () => {
  it('holds none of the demo', async () => {
    const output = await realBuild();
    const chunks = output.filter((item) => item.type === 'chunk');
    expect(chunks.length).toBeGreaterThan(0);
    for (const chunk of chunks) {
      expect(chunk.moduleIds?.filter((id) => id.includes('/src/demo/')), chunk.fileName).toEqual([]);
    }
    for (const item of output) {
      if (/\.(js|css|html|webmanifest)$/.test(item.fileName)) expect(text(item), item.fileName).not.toContain(BANNER);
    }
  }, 120_000);

  it('keeps its base, its output folder and its entry', async () => {
    const output = await realBuild();
    expect(output.some((item) => item.fileName === 'index.html')).toBe(true);
    expect(text(named(output, 'index.html'))).toContain('src="/assets/');

    const { default: config } = await import('../../vite.config');
    expect(config.base).toBe('/');
    expect(config.build?.outDir?.replace(/\\/g, '/')).toMatch(/wwwroot\/apps\/hatch$/);
    expect(config.build?.rolldownOptions?.input).toBeUndefined();
  }, 120_000);
});

describe('normaliseBase', () => {
  it('gives the base its two slashes', () => {
    expect(normaliseBase(undefined)).toBe('/');
    expect(normaliseBase('')).toBe('/');
    expect(normaliseBase('/')).toBe('/');
    expect(normaliseBase('hatch/demo')).toBe('/hatch/demo/');
    expect(normaliseBase('/hatch/demo/')).toBe('/hatch/demo/');
  });
});

describe('the demo build under a sub-path', () => {
  it('has a page whose every address is under the base, and no outside request', async () => {
    const html = text(named(await demoBuild(), 'index.html'));
    expect(html).not.toContain('fonts.googleapis');
    expect(html).not.toContain('/api/ui-logs');
    expect(html).not.toContain('<script>');
    const addresses = [...html.matchAll(/\s(?:src|href)="([^"]*)"/g)].map((match) => match[1]);
    expect(addresses.length).toBeGreaterThan(3);
    for (const address of addresses) expect(address.startsWith(BASE), address).toBe(true);
  }, 120_000);

  it('stamps no revision into the page', async () => {
    const html = text(named(await demoBuild(), 'index.html'));
    expect(html).not.toMatch(/HATCH_(REVISION|SEQUENCE|SETUP_GUIDE)/i);
    expect(html).not.toMatch(/name="hatch[-:]/i);
  }, 120_000);

  it('carries its own font', async () => {
    const output = await demoBuild();
    expect(output.some((item) => item.fileName.endsWith('.woff2'))).toBe(true);
    for (const item of output) {
      if (item.fileName.endsWith('.css')) expect(text(item), item.fileName).not.toContain('fonts.googleapis');
    }
  }, 120_000);

  it('has a manifest that starts, scopes and draws its icons under the base', async () => {
    const manifest = JSON.parse(text(named(await demoBuild(), 'manifest.webmanifest'))) as {
      id: string;
      start_url: string;
      scope: string;
      icons: { src: string }[];
    };
    expect(manifest.id).toBe(BASE);
    expect(manifest.start_url).toBe(BASE);
    expect(manifest.scope).toBe(BASE);
    expect(manifest.icons.length).toBeGreaterThan(0);
    for (const icon of manifest.icons) expect(icon.src.startsWith(BASE)).toBe(true);
  }, 120_000);

  it('emits the icons the page names', async () => {
    const output = await demoBuild();
    expect(output.some((item) => item.fileName === 'favicon.svg')).toBe(true);
    expect(output.some((item) => item.fileName === 'icons/apple-touch-icon.png')).toBe(true);
  }, 120_000);

  it('holds the banner', async () => {
    const output = await demoBuild();
    expect(output.some((item) => item.type === 'chunk' && text(item).includes(BANNER))).toBe(true);
  }, 120_000);
});
