/* The build step that writes Peck's sw.js. A browser takes a new worker only
   when those bytes change, so these pin both when they do and when they do not. */
/// <reference types="node" />
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { build } from 'vite';
import { afterEach, describe, expect, it } from 'vitest';
import { editorFiles, listKeptFiles, renderWorker } from '../../vite-plugin-peck-worker.mjs';

const app = fileURLToPath(new URL('../..', import.meta.url));
const template = readFileSync(join(app, 'worker', 'sw.js'), 'utf8');

const made: string[] = [];

afterEach(() => {
  for (const folder of made.splice(0)) rmSync(folder, { recursive: true, force: true });
});

function folder(): string {
  const path = mkdtempSync(join(tmpdir(), 'hatch-peck-worker-'));
  made.push(path);
  return path;
}

/** An index.html as the build writes one, with the stamps given. */
const page = (revision: string, sequence: string, script = 'send()') => `<!doctype html>
<head>
<meta name="hatch-revision" content="${revision}">
<meta name="hatch-sequence" content="${sequence}">
<meta name="hatch-app" content="peck">
<script>window.__hatchRevision = "${revision}";
window.__hatchSequence = "${sequence}";
${script}</script>
</head>`;

/** A built folder, as small as it can be and still hold one of each thing. */
function builtFolder(changes: Record<string, string> = {}): string {
  const root = folder();
  const files: Record<string, string> = {
    'index.html': page('dev', '0'),
    'sw.js': 'the last build’s worker',
    'manifest.webmanifest': '{}',
    'icons/icon-192.png': 'icon',
    'assets/app-ABC.js': 'script',
    'assets/Zed-ABC.woff2': 'font',
    'assets/Zed-ABC.woff': 'older font',
    ...changes,
  };
  for (const [path, content] of Object.entries(files)) {
    mkdirSync(dirname(join(root, path)), { recursive: true });
    writeFileSync(join(root, path), content);
  }
  return root;
}

const worker = (root: string, source = template) => renderWorker(source, listKeptFiles(root, '/peck/'));

const hashOf = (content: string) => createHash('sha256').update(content).digest('hex').slice(0, 16);

describe('the kept files', () => {
  it('are every file but the worker and the .woff fonts, by url, sorted without locale rules', () => {
    const files = listKeptFiles(builtFolder(), '/peck/');

    expect(files.map(([url]) => url)).toEqual([
      '/peck/assets/Zed-ABC.woff2',
      '/peck/assets/app-ABC.js',
      '/peck/icons/icon-192.png',
      '/peck/index.html',
      '/peck/manifest.webmanifest',
    ]);
    expect(files.find(([url]) => url === '/peck/icons/icon-192.png')?.[1]).toBe(hashOf('icon'));
  });

  it('hash index.html without the revision and sequence it is stamped with', () => {
    const first = builtFolder({ 'index.html': page('abc123', '41') });
    const second = builtFolder({ 'index.html': page('def456', '42') });

    expect(worker(second)).toBe(worker(first));
  });

  it('hash the rest of index.html, the stamping script included', () => {
    const first = builtFolder();
    const second = builtFolder({ 'index.html': page('dev', '0', 'sendMore()') });

    expect(worker(second)).not.toBe(worker(first));
  });

  it('leaves out whatever `leave` names, the worker and the .woff fonts still among them', () => {
    const root = builtFolder({ 'assets/monaco-XYZ.js': 'monaco', 'assets/editor.worker-ABC.js': 'worker' });

    const files = listKeptFiles(root, '/peck/', new Set(['assets/monaco-XYZ.js', 'assets/editor.worker-ABC.js']));

    expect(files.map(([url]) => url)).not.toContain('/peck/assets/monaco-XYZ.js');
    expect(files.map(([url]) => url)).not.toContain('/peck/assets/editor.worker-ABC.js');
  });
});

describe('the editor’s own files', () => {
  it('reaches both Monaco chunks, what each imports, and the worker asset, and nothing else', () => {
    const bundle = {
      'assets/monaco-ABC.js': { type: 'chunk', fileName: 'assets/monaco-ABC.js', moduleIds: ['/repo/node_modules/monaco-editor/esm/vs/editor/editor.api.js'], viteMetadata: { importedAssets: new Set(['assets/codicon-DEF.ttf']), importedCss: new Set<string>() } },
      'assets/markdown-GHI.js': { type: 'chunk', fileName: 'assets/markdown-GHI.js', moduleIds: ['/repo/node_modules/monaco-editor/esm/vs/basic-languages/markdown/markdown.js'], viteMetadata: { importedAssets: new Set<string>(), importedCss: new Set(['assets/monaco-JKL.css']) } },
      'assets/vite-preload-MNO.js': { type: 'chunk', fileName: 'assets/vite-preload-MNO.js', moduleIds: ['/repo/node_modules/vite/preload-helper.js'] },
      'assets/editor.worker-PQR.js': { type: 'asset', fileName: 'assets/editor.worker-PQR.js' },
      'assets/codicon-DEF.ttf': { type: 'asset', fileName: 'assets/codicon-DEF.ttf' },
      index: { type: 'chunk', fileName: 'index.js', moduleIds: ['/repo/apps/peck/src/main.tsx'] },
    };

    const files = editorFiles(bundle);

    expect(files.sort()).toEqual(['assets/codicon-DEF.ttf', 'assets/editor.worker-PQR.js', 'assets/markdown-GHI.js', 'assets/monaco-ABC.js', 'assets/monaco-JKL.css'].sort());
    expect(files).not.toContain('assets/vite-preload-MNO.js');
  });
});

describe('the worker as built', () => {
  it('carries the list and a name of its own', () => {
    const root = builtFolder();
    const source = worker(root);

    expect(source).toContain(`const KEEP = /*peck:keep*/ ${JSON.stringify(listKeptFiles(root, '/peck/'))}`);
    expect(source).toMatch(/const CACHE = \/\*peck:name\*\/ 'peck-keep-[0-9a-f]{16}'/);
  });

  it('is the same bytes for the same files', () => {
    expect(worker(builtFolder())).toBe(worker(builtFolder()));
  });

  it('changes with one byte of an icon', () => {
    const changed = builtFolder({ 'icons/icon-192.png': 'icoN' });

    expect(nameIn(worker(changed))).not.toBe(nameIn(worker(builtFolder())));
  });

  it('takes a new cache name with one byte of the worker', () => {
    const root = builtFolder();

    expect(nameIn(worker(root, `${template} `))).not.toBe(nameIn(worker(root)));
  });

  it.each(['/*peck:keep*/', '/*peck:name*/'])('refuses a worker without %s', (marker) => {
    expect(() => worker(builtFolder(), template.replace(marker, ''))).toThrow(marker);
  });
});

function nameIn(source: string): string {
  const name = /'(peck-keep-[0-9a-f]{16})'/.exec(source)?.[1];
  if (!name) throw new Error('no cache name');
  return name;
}

describe('a build of Peck', () => {
  const stamps = ['HATCH_REVISION', 'HATCH_SEQUENCE', 'NODE_ENV'] as const;
  const before = stamps.map((name) => [name, process.env[name]] as const);

  afterEach(() => {
    for (const [name, value] of before) {
      if (value === undefined) delete process.env[name];
      else process.env[name] = value;
    }
  });

  async function buildAt(revision: string, sequence: string): Promise<string> {
    process.env.HATCH_REVISION = revision;
    process.env.HATCH_SEQUENCE = sequence;
    process.env.NODE_ENV = 'production';
    const outDir = folder();
    await build({
      root: app,
      configFile: join(app, 'vite.config.ts'),
      logLevel: 'silent',
      build: { outDir, emptyOutDir: true },
    });
    return outDir;
  }

  it('writes the same sw.js beside index.html whatever the revision and sequence', async () => {
    const first = await buildAt('1111111', '1');
    const second = await buildAt('2222222', '2');

    for (const out of [first, second]) expect(existsSync(join(out, 'index.html'))).toBe(true);
    expect(readFileSync(join(second, 'index.html'), 'utf8')).toContain('2222222');

    const source = readFileSync(join(first, 'sw.js'), 'utf8');
    expect(readFileSync(join(second, 'sw.js'), 'utf8')).toBe(source);
    expect(() => new Function(source)).not.toThrow();
    expect(source).toContain('"/peck/index.html"');
    expect(source).not.toContain('.woff"');
  }, 30_000);

  // HA-3284, criterion 7: the editor's own files are never in the worker's keep
  // list, so a touch screen or a page with no note box never downloads them.
  it('keeps the preload helper but none of the editor', async () => {
    const out = await buildAt('1111111', '1');

    const source = readFileSync(join(out, 'sw.js'), 'utf8');
    expect(source).toContain('vite-preload-');
    expect(source).toContain('"/peck/index.html"');
    for (const marker of ['editor.worker-', 'monaco-', 'markdown-', 'codicon-']) expect(source).not.toContain(marker);
  }, 30_000);
});
