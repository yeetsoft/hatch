/// <reference types="node" />
import { build } from 'vite'
import { spawnSync } from 'node:child_process'
import { readFileSync, mkdtempSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import type { Chunk } from '../lib/mermaidChunkGraph'

const __dirname = dirname(fileURLToPath(import.meta.url))
const configFile = resolve(__dirname, '../../vite.config.ts')

const ENV_KEYS_TO_CLEAR = ['base_url', 'base_path', 'GITHUB_SERVER_URL', 'GITHUB_REPOSITORY']

export async function buildSite(
  env?: Record<string, string | undefined>,
): Promise<{ dir: string; read(file: string): string; output: Chunk[] }> {
  const savedEnv = { ...process.env }
  try {
    for (const key of ENV_KEYS_TO_CLEAR) delete process.env[key]
    for (const [key, value] of Object.entries(env ?? {})) {
      if (value === undefined) delete process.env[key]
      else process.env[key] = value
    }

    const dir = mkdtempSync(join(tmpdir(), 'hatch-site-'))
    const result = await build({
      configFile,
      logLevel: 'silent',
      build: { outDir: dir },
    })
    // No watcher here (`build: { watch: undefined }` is the default), so
    // `build` resolves to a single output rather than an array of them.
    const { output } = result as { output: Chunk[] }

    return { dir, read: (file: string) => readFileSync(join(dir, file), 'utf8'), output }
  } finally {
    for (const key of Object.keys(process.env)) delete process.env[key]
    Object.assign(process.env, savedEnv)
  }
}

const demoScript = resolve(__dirname, '../../scripts/build-demo.mjs')

/**
 * `buildSite`, then the demo built into `<dir>/demo` the way `npm run build` does.
 * Kept apart from `buildSite` so the suites that need no demo do not wait for it.
 * `env` reaches the demo's build as well as the site's.
 */
export async function buildSiteWithDemo(
  env?: Record<string, string | undefined>,
): ReturnType<typeof buildSite> {
  const site = await buildSite(env)
  const childEnv: Record<string, string | undefined> = { ...process.env }
  for (const key of ENV_KEYS_TO_CLEAR) delete childEnv[key]
  for (const [key, value] of Object.entries(env ?? {})) {
    if (value === undefined) delete childEnv[key]
    else childEnv[key] = value
  }
  const run = spawnSync(process.execPath, [demoScript, join(site.dir, 'demo')], {
    env: childEnv as NodeJS.ProcessEnv,
    encoding: 'utf8',
  })
  if (run.status !== 0) throw new Error(`the demo build failed (${run.status}):\n${run.stdout}\n${run.stderr}`)
  return site
}
