// Builds the static demo (apps/hatch) into the site's output, under `demo/`.
// Run after `vite build`, which empties `dist`: `npm run build` chains them.
// An optional first argument names another output folder.
//
// A script rather than an inline `VAR=x cmd`, which Windows' shell does not read.
import { spawnSync } from 'node:child_process'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const here = dirname(fileURLToPath(import.meta.url))
const hatchApp = resolve(here, '../../hatch')
const outDir = resolve(process.argv[2] ?? resolve(here, '../dist/demo'))

// The site's own base path, with the demo folder under it. An empty `base_path`
// gives `/demo`, which the demo's config turns into `/demo/`.
const env = {
  ...process.env,
  DEMO_BASE: `${process.env.base_path ?? ''}/demo`,
  DEMO_OUT_DIR: outDir,
}

const run = spawnSync('npx', ['vite', 'build', '-c', 'vite.demo.config.ts'], {
  cwd: hatchApp,
  stdio: 'inherit',
  env,
  shell: process.platform === 'win32',
})
process.exit(run.status ?? 1)
