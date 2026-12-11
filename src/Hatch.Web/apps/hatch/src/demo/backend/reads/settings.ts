/* Settings, backups, the runner download and the other things an operator
   sets up. The demo has none of them set up, and says so. */

import type { BackupStatus, HatchSettings, PeckState, RunnerDownloads } from '../../../types';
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
  get('/api/goose/runs', () => json([])),
  get('/api/goose/findings', () => json([])),
];
