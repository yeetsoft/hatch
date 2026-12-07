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

/**
 * The files of a built Peck the worker keeps, as `base` serves them. All but the
 * worker itself and the `.woff` fonts: every browser that runs a worker reads
 * the `.woff2` beside each.
 */
export function listKeptFiles(folder: string, base: string): KeptFile[] {
  return filesIn(folder)
    .filter((path) => path !== WORKER && !path.endsWith('.woff'))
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
    // After the write, so the list is of what is on disk: the public files too.
    writeBundle() {
      const out = resolve(config.root, config.build.outDir)
      const template = readFileSync(new URL('./worker/sw.js', import.meta.url), 'utf8')
      writeFileSync(join(out, WORKER), renderWorker(template, listKeptFiles(out, config.base)))
    },
  }
}
