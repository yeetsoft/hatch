/**
 * Writes Peck's service worker, `sw.js`, beside the built index.html: the
 * hand-written `worker/sw.js` with the list of files to keep, and a cache name,
 * filled in.
 *
 * The browser takes a new worker only when the bytes of `sw.js` change, so they
 * change when the worker or a kept file does and at no other time. That is why
 * index.html is hashed with the build's revision and sequence blanked
 * (../../vite-plugin-hatch-revision.mts): they move on every commit, including
 * the ones that change nothing of Peck's. It is the built file that is hashed,
 * not the source, because the built one also carries that plugin's script.
 */
import { createHash } from 'node:crypto'
import { readFileSync, readdirSync, writeFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import type { Plugin, ResolvedConfig } from 'vite'

/** A kept file: where it is served, and a hash of what is in it. */
export type KeptFile = [url: string, hash: string]

const WORKER = 'sw.js'
const KEEP_MARKER = '/*peck:keep*/'
const NAME_MARKER = '/*peck:name*/'
const KEEP_LINE = `const KEEP = ${KEEP_MARKER} []`
const NAME_LINE = `const CACHE = ${NAME_MARKER} 'peck-keep-dev'`

const shortHash = (content: string | Uint8Array) =>
  createHash('sha256').update(content).digest('hex').slice(0, 16)

/** Every file under `folder`, as a path from it with `/` separators. */
function filesIn(folder: string, under = ''): string[] {
  return readdirSync(join(folder, under), { withFileTypes: true }).flatMap((entry) => {
    const path = under ? `${under}/${entry.name}` : entry.name
    return entry.isDirectory() ? filesIn(folder, path) : [path]
  })
}

function withoutStamps(html: string): string {
  return html
    .replace(/(<meta name="hatch-(?:revision|sequence)" content=")[^"]*"/g, '$1"')
    .replace(/(window\.__hatch(?:Revision|Sequence) = )"(?:[^"\\]|\\.)*"/g, '$1""')
}

/** The two fields `editorFiles` reads off a built chunk or asset. Kept local,
    as editorChunk.test.ts's own `Chunk` type is, rather than reached through
    rollup's (unlisted, transitive) types. */
interface BundleItem {
  type: string
  fileName: string
  moduleIds?: string[]
  viteMetadata?: { importedAssets?: Set<string>; importedCss?: Set<string> }
}

/**
 * The files a built Peck's editor chunks pull in: both Monaco chunks -
 * whatever reaches `node_modules/monaco-editor` - what each imports directly
 * (its font, its CSS), and the worker asset (`assets/editor.worker-*`, which
 * carries no `originalFileNames` to find it by). None of these belong in the
 * service worker's keep list (HA-3284, criterion 7): a page with no note box
 * and a touch screen, which never asks for the editor, should never have it
 * downloaded for them. The preload helper's own chunk is left out on purpose
 * - Peck's entry needs it whether or not the editor ever is.
 */
export function editorFiles(bundle: Record<string, BundleItem>): string[] {
  const files: string[] = []
  for (const item of Object.values(bundle)) {
    if (item.type === 'chunk' && item.moduleIds?.some((id) => id.includes('node_modules/monaco-editor'))) {
      files.push(item.fileName, ...(item.viteMetadata?.importedAssets ?? []), ...(item.viteMetadata?.importedCss ?? []))
    } else if (item.type === 'asset' && /^assets\/editor\.worker-/.test(item.fileName)) {
      files.push(item.fileName)
    }
  }
  return files
}

/**
 * The files of a built Peck the worker keeps, as `base` serves them. All but the
 * worker itself, the `.woff` fonts (every browser that runs a worker reads
 * the `.woff2` beside each) and `leave`, which the editor's own files are
 * passed as.
 */
export function listKeptFiles(folder: string, base: string, leave: Set<string> = new Set()): KeptFile[] {
  return filesIn(folder)
    .filter((path) => path !== WORKER && !path.endsWith('.woff') && !leave.has(path))
    .map((path): KeptFile => {
      const file = join(folder, path)
      const content = path === 'index.html' ? withoutStamps(readFileSync(file, 'utf8')) : readFileSync(file)
      return [base + path, shortHash(content)]
    })
    // By code unit rather than by locale, so every machine writes one order.
    .sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0))
}

/** The worker as it ships: `template` keeping `files`, under a name of its own. */
export function renderWorker(template: string, files: KeptFile[]): string {
  const list = JSON.stringify(files)
  // Over the worker as well as the list: an edit to the worker alone must not
  // reuse the cache the running one is serving from.
  const name = `peck-keep-${shortHash(`${template}\0${list}`)}`

  const fill = (source: string, line: string, filled: string) => {
    if (!source.includes(line)) throw new Error(`Peck's worker has no line reading: ${line}`)
    return source.replace(line, () => filled)
  }

  return fill(
    fill(template, KEEP_LINE, `const KEEP = ${KEEP_MARKER} ${list}`),
    NAME_LINE,
    `const CACHE = ${NAME_MARKER} '${name}'`,
  )
}

export function peckWorker(): Plugin {
  let config: ResolvedConfig

  return {
    name: 'peck-worker',
    apply: 'build',
    configResolved(resolved) {
      config = resolved
    },
    // After the write, so the list is of what is on disk: the public files
    // too, which `generateBundle` runs before. Rolldown's `writeBundle` hands
    // the bundle to this hook as well, which is what `editorFiles` reads.
    writeBundle(_options, bundle) {
      const out = resolve(config.root, config.build.outDir)
      const template = readFileSync(new URL('./worker/sw.js', import.meta.url), 'utf8')
      const leave = new Set(editorFiles(bundle as unknown as Record<string, BundleItem>))
      writeFileSync(join(out, WORKER), renderWorker(template, listKeptFiles(out, config.base, leave)))
    },
  }
}
