import { defineConfig, type Plugin, type UserConfig } from 'vite'
import react from '@vitejs/plugin-react'
import { readFileSync, readdirSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, resolve } from 'node:path'

// The static demo (HA-3198): the same app, answered by a fake backend, built as
// plain files that run from any sub-path. Its own config, so the real
// vite.config.ts - its base, output folder and entry - is not touched by it.
//
// The two inputs are DEMO_BASE and DEMO_OUT_DIR, not HATCH_*: the leak scan
// reads HATCH_* values out of the output, and the base is meant to appear there.
const __dirname = dirname(fileURLToPath(import.meta.url))
const publicDir = resolve(__dirname, 'public')

export interface DemoInputs {
  /** Where the demo is served from, such as `/hatch/demo/`. Defaults to `/`. */
  base?: string
  /** Where the files go, from this app's folder when relative. Defaults to `dist/demo`. */
  outDir?: string
}

/** A base with a leading and a trailing slash, which is what Vite wants. */
export function normaliseBase(base: string | undefined): string {
  const trimmed = (base ?? '').trim()
  if (trimmed === '' || trimmed === '/') return '/'
  return `/${trimmed.replace(/^\/+/, '').replace(/\/+$/, '')}/`
}

/**
 * The files the real build gets from `public/`, emitted under the demo's base.
 * Not `publicDir`: the manifest has to be rewritten, and the copy has to be
 * named, so that nothing else in `public/` (the docs page for a home server)
 * ships.
 */
function publicAssets(base: string): Plugin {
  return {
    name: 'hatch-demo-public-assets',
    generateBundle() {
      this.emitFile({
        type: 'asset',
        fileName: 'favicon.svg',
        source: readFileSync(resolve(publicDir, 'favicon.svg')),
      })
      for (const name of readdirSync(resolve(publicDir, 'icons'))) {
        if (!name.endsWith('.png')) continue
        this.emitFile({
          type: 'asset',
          fileName: `icons/${name}`,
          source: readFileSync(resolve(publicDir, 'icons', name)),
        })
      }

      const manifest = JSON.parse(readFileSync(resolve(publicDir, 'manifest.webmanifest'), 'utf8')) as {
        icons: { src: string }[]
      } & Record<string, unknown>
      manifest.id = base
      manifest.start_url = base
      manifest.scope = base
      manifest.icons = manifest.icons.map((icon) => ({ ...icon, src: `${base}${icon.src.replace(/^\/+/, '')}` }))
      this.emitFile({
        type: 'asset',
        fileName: 'manifest.webmanifest',
        source: `${JSON.stringify(manifest, null, 2)}\n`,
      })
    },
  }
}

export function demoConfig(inputs: DemoInputs = {}): UserConfig {
  const base = normaliseBase(inputs.base)
  return {
    root: resolve(__dirname, 'src/demo'),
    base,
    // `hatchRevision` is left out on purpose: it stamps the build machine's
    // HATCH_* environment into the page. The demo has no revision to offer.
    plugins: [react(), publicAssets(base)],
    publicDir: false,
    build: {
      outDir: resolve(__dirname, inputs.outDir ?? 'dist/demo'),
      emptyOutDir: true,
    },
  }
}

export default defineConfig(() => demoConfig({ base: process.env.DEMO_BASE, outDir: process.env.DEMO_OUT_DIR }))
