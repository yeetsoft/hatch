import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import { hatchRevision } from '../../vite-plugin-hatch-revision.mjs'
import { peckWorker } from './vite-plugin-peck-worker.mjs'
import { fileURLToPath } from 'node:url'
import { dirname, resolve } from 'node:path'

// Bundles straight into the ASP.NET Core static files folder that Hatch.Api
// serves at /peck (see Program.cs).
const __dirname = dirname(fileURLToPath(import.meta.url))
const projectRoot = resolve(__dirname, '../../../..')

export default defineConfig({
  base: '/peck/',
  plugins: [react(), hatchRevision({ app: 'peck' }), peckWorker()],
  build: {
    outDir: resolve(projectRoot, 'src/Hatch.Api/wwwroot/apps/peck'),
    emptyOutDir: true,
  },
})
