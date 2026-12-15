// Builds the static demo under a sub-path and serves it, for a local look.
// `npm run demo -w apps/hatch`; DEMO_BASE and DEMO_OUT_DIR override the defaults.
// A script rather than an inline `VAR=x cmd`, which Windows' shell does not read.
import { spawnSync } from 'node:child_process';

const env = { ...process.env, DEMO_BASE: process.env.DEMO_BASE ?? '/hatch/demo/' };

for (const command of ['build', 'preview']) {
  const run = spawnSync('npx', ['vite', command, '-c', 'vite.demo.config.ts'], {
    stdio: 'inherit',
    env,
    shell: process.platform === 'win32',
  });
  if (run.status !== 0) process.exit(run.status ?? 1);
}
