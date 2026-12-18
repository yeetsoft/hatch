/* Settings, backups, the runner download and the other things an operator
   sets up. The demo has none of them set up, and says so. */

import type { BackupStatus, HatchSettings, PeckState, RunnerDownloads, RunningWorkSession } from '../../../types';
import { get, json, type Route } from '../router';

export const routes: Route[] = [
  get('/api/settings', () => {
    const settings: HatchSettings = {
      claudeSubscriptionToken: '',
      codexApiKey: '',
      xaiApiKey: '',
      localPersonNameApplies: false,
      localPersonName: '',
      defaultMaxTokens: null,
      defaultMaxTokensPerHour: null,
      canSaveSecrets: false,
      secretStates: { claudeSubscriptionToken: 'unset', codexApiKey: 'unset', xaiApiKey: 'unset' },
      peckEnabled: false,
      heavyRowThreshold: 80,
    };
    return json(settings);
  }),
  get('/api/backup', () => {
    const backup: BackupStatus = {
      configured: false,
      path: null,
      keepDays: 14,
      lastSuccessfulAt: null,
      lastAttemptAt: null,
      lastOutcome: 'not-configured',
      lastError: null,
      folderReadable: false,
      folderProblem: null,
      copies: [],
    };
    return json(backup);
  }),
  get('/api/runner', () => {
    const downloads: RunnerDownloads = { revision: 'demo', downloads: [] };
    return json(downloads);
  }),
  get('/api/peck', () => {
    const peck: PeckState = { enabled: false };
    return json(peck);
  }),
  /* Nobody is clocked in on the demo. The board never asks - Peck is off above, and the mark reads only while
     it is on - so this answers the read the client holds, and nothing calls it. */
  get('/api/me/work-sessions/running', () => {
    const running: RunningWorkSession = { session: null };
    return json(running);
  }),
  get('/api/goose/runs', () => json([])),
  get('/api/goose/findings', () => json([])),
  get('/api/goose/actions', () => json([])),
];
