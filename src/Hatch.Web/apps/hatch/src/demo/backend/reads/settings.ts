/* Settings, backups, the runner download and the other things an operator
   sets up. The demo has none of them set up, and says so. */

import type { BackupStatus, HatchSettings, Part, PeckState, RunnerDownloads, RunningWorkSession } from '../../../types';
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
  /* The demo wears no holiday look: nothing is on, so the store keeps an answer that dresses no day. */
  get('/api/holidays', () => json({ enabled: false, choices: {} })),
  /* Nobody is clocked in on the demo. The board never asks - Peck is off above, and the mark reads only while
     it is on - so this answers the read the client holds, and nothing calls it. */
  get('/api/me/work-sessions/running', () => {
    const running: RunningWorkSession = { session: null };
    return json(running);
  }),
  get('/api/goose/runs', () => json([])),
  get('/api/goose/findings', () => json([])),
  get('/api/goose/actions', () => json([])),
  /* The Chief of Staiff is off on the demo: nothing has been watched or passed. It still names the runner whose
     session takes no passes, so the Runners page has a line to show. A real board with a runner named is on. */
  get('/api/parts/board', () => {
    const part: Part = {
      name: 'board',
      runner: 'Nimbus',
      runnerTakes: { state: 'cannot', why: 'its agent runs with no tools' },
      glanceModel: null,
      lookModel: null,
      gapMinutes: 15,
      passesPerDay: 48,
      askedAt: null,
      askedBy: null,
      lastPass: null,
      openPass: null,
      lastLookAt: null,
      state: { on: false, stopped: false, why: null, lastLookAt: null, lastPassAt: null },
    };
    return json(part);
  }),
  get('/api/parts/board/passes', () => json([])),
  get('/api/parts/board/looks', () => json([])),
  get('/api/parts/board/threads', () => json([])),
  get('/api/parts/board/actions', () =>
    json([
      {
        kind: 'set-human-work',
        words: 'Set as human work',
        undoable: true,
        level: 'propose',
        setBy: null,
        setAt: null,
        last30Days: { pressed: 0, refused: 0, ranOut: 0, doneAlone: 0, undone: 0 },
      },
      {
        kind: 'reorder-card',
        words: 'Move the card',
        undoable: true,
        level: 'propose',
        setBy: null,
        setAt: null,
        last30Days: { pressed: 0, refused: 0, ranOut: 0, doneAlone: 0, undone: 0 },
      },
      {
        kind: 'start-ambition',
        words: 'Start the ambition',
        undoable: false,
        level: 'propose',
        setBy: null,
        setAt: null,
        last30Days: { pressed: 0, refused: 0, ranOut: 0, doneAlone: 0, undone: 0 },
      },
    ]),
  ),
  get('/api/parts/proposals', () => json([])),
  get('/api/waiting', () => json({ items: [] })),
];
