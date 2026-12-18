import { describe, expect, it } from 'vitest';
import {
  compactTokens,
  compactTokensOrDash,
  costPhrase,
  costTitle,
  durationPhrase,
  entryMark,
  entryTitle,
  errorPhrase,
  hasDescendantSpend,
  modelEffortPhrase,
  outcomePhrase,
  modelRunPhrase,
  shortDigest,
  moneyPhrase,
  ownPhrase,
  parseTokenCount,
  playbookFileShowCommand,
  playbookSourcePhrase,
  readsLabel,
  resumeCommand,
  showsWorkLog,
  thousands,
  totalsPhrase,
  transitionPhrase,
  UNPRICED_TITLE,
} from './workLog';
import type { Status, WorkLog, WorkLogEntry, WorkLogTotals } from '../types';

const totals = (over: Partial<WorkLogTotals> = {}): WorkLogTotals => ({
  sessions: 1,
  errors: 0,
  inputTokens: 900,
  outputTokens: 280,
  cacheCreationTokens: 3_200,
  cacheReadTokens: 59_000,
  totalTokens: 63_380,
  costUsd: 3.41,
  unpricedSessions: 0,
  durationMs: 842_000,
  ...over,
});

const entry = (over: Partial<WorkLogEntry> = {}): WorkLogEntry => ({
  id: 1,
  sessionId: '3d1abf4f-aaaa-4000-8000-000000000001',
  agent: 'claude',
  startedAt: '2026-09-07T02:40:00Z',
  endedAt: '2026-09-07T02:54:02Z',
  durationMs: 842_000,
  title: 'Wired the battery into the nav',
  summary: 'Read the headroom server-side and drew the ring.',
  described: true,
  isError: false,
  outcome: null,
  reason: null,
  turns: 41,
  costUsd: 3.41,
  inputTokens: 900,
  outputTokens: 280,
  cacheCreationTokens: 3_200,
  cacheReadTokens: 59_000,
  totalTokens: 63_380,
  models: [],
  requests: 42,
  peakContextTokens: 140_000,
  promptChars: 16_533,
  playbookSource: null,
  playbookFileTrunk: null,
  playbookFileSha: null,
  playbookFileHash: null,
  playbookKey: null,
  playbookFromStatusId: null,
  playbookToStatusId: null,
  issueType: null,
  playbookModel: null,
  playbookEffort: null,
  modelFrom: null,
  effortFrom: null,
  rowModel: null,
  rowEffort: null,
  pickSide: null,
  pickBy: null,
  dispatchModel: null,
  modelPlacement: null,
  modelDigest: null,
  reads: [],
  ...over,
});

const statuses: Status[] = [
  {
    id: 1,
    name: 'To Do',
    sortOrder: 1,
    isTerminal: false,
    isDeferred: false,
    isWip: false,
    expressSkips: false,
    parentPulls: false,
    agentFiles: false,
    isImplementation: false,
    isProtected: false,
    mergesPullRequest: false,
    runnerTags: [],
    color: '#888888',
  },
  {
    id: 2,
    name: 'In Review',
    sortOrder: 2,
    isTerminal: false,
    isDeferred: false,
    isWip: false,
    expressSkips: false,
    parentPulls: false,
    agentFiles: false,
    isImplementation: false,
    isProtected: false,
    mergesPullRequest: false,
    runnerTags: [],
    color: '#888888',
  },
];

const log = (over: Partial<WorkLog> = {}): WorkLog => ({
  key: 'AER-12',
  totals: totals(),
  own: totals(),
  entries: [entry()],
  ...over,
});

describe('parseTokenCount', () => {
  it('accepts every stated form', () => {
    expect(parseTokenCount('500000')).toBe(500_000);
    expect(parseTokenCount('007')).toBe(7);
    expect(parseTokenCount('500k')).toBe(500_000);
    expect(parseTokenCount('500K')).toBe(500_000);
    expect(parseTokenCount('2k')).toBe(2_000);
    expect(parseTokenCount('2M')).toBe(2_000_000);
    expect(parseTokenCount('2m')).toBe(2_000_000);
    expect(parseTokenCount('1.5M')).toBe(1_500_000);
    expect(parseTokenCount('0.5M')).toBe(500_000);
    expect(parseTokenCount('1.0M')).toBe(1_000_000);
  });

  it('refuses everything else, exactly as the C# twin does', () => {
    for (const text of [
      '',
      ' 500k',
      '500k ',
      ' 5',
      '5 ',
      '0',
      '0k',
      '0.0M',
      '-5',
      '+5',
      '1.5k',
      '1.25M',
      '.5M',
      '1.M',
      '1e6',
      '1,000',
      '500kk',
      '5kk',
      '2MM',
      '2 M',
      'lots',
      'M',
      'k',
      '٥٠٠',
      '٥٠٠k',
      '12345678901234567890',
    ]) {
      expect(parseTokenCount(text), JSON.stringify(text)).toBeNull();
    }
  });

  it('refuses a count too large to hold exactly, without throwing', () => {
    expect(parseTokenCount('99999999999999999M')).toBeNull();
    expect(parseTokenCount('99999999999999999999M')).toBeNull();
    expect(parseTokenCount('99999999999999999k')).toBeNull();
  });

  it('reads back what compactTokens says', () => {
    for (const n of [140_000, 200_000, 500_000, 1_200_000, 2_000_000]) {
      expect(parseTokenCount(compactTokens(n))).toBe(n);
    }
  });
});

describe('thousands', () => {
  it('separates with commas whatever the viewer locale', () => {
    expect(thousands(500_000)).toBe('500,000');
    expect(thousands(2_000_000)).toBe('2,000,000');
  });
});

describe('compactTokens', () => {
  it('says millions to one place and thousands to none', () => {
    expect(compactTokens(1_400_000)).toBe('1.4M');
    expect(compactTokens(912_400)).toBe('912k');
    expect(compactTokens(840)).toBe('840');
  });

  it('crosses each threshold the way a reader expects', () => {
    // 999_500 rounds to 1000k, which reads as a bug. The million branch takes
    // it first.
    expect(compactTokens(1_000_000)).toBe('1M');
    expect(compactTokens(999)).toBe('999');
    expect(compactTokens(1_000)).toBe('1k');
  });

  it('says zero rather than nothing', () => {
    expect(compactTokens(0)).toBe('0');
    expect(compactTokens(-1)).toBe('0');
    expect(compactTokens(Number.NaN)).toBe('0');
  });
});

describe('compactTokensOrDash', () => {
  it('draws a dash for a figure no run ever reported', () => {
    expect(compactTokensOrDash(null)).toBe('—');
  });

  it('otherwise reads exactly as compactTokens does', () => {
    expect(compactTokensOrDash(912_400)).toBe(compactTokens(912_400));
  });
});

describe('moneyPhrase', () => {
  it('keeps enough places that a cheap session does not read as free', () => {
    expect(moneyPhrase(3.4123)).toBe('$3.41');
    expect(moneyPhrase(0.0012)).toBe('$0.0012');
    expect(moneyPhrase(0.01)).toBe('$0.01');
  });

  it('says $0 only when it is', () => {
    expect(moneyPhrase(0)).toBe('$0');
    expect(moneyPhrase(Number.NaN)).toBe('$0');
  });
});

describe('costPhrase', () => {
  it('draws a dash for a session whose agent reported no price at all', () => {
    expect(costPhrase(null)).toBe('—');
  });

  it('otherwise reads exactly as moneyPhrase does, a real zero included', () => {
    expect(costPhrase(0)).toBe(moneyPhrase(0));
    expect(costPhrase(3.4123)).toBe(moneyPhrase(3.4123));
  });
});

describe('costTitle', () => {
  it('explains the dash', () => {
    expect(costTitle(null)).toBe(UNPRICED_TITLE);
  });

  it('says nothing for a priced row, which needs no explaining', () => {
    expect(costTitle(0)).toBeUndefined();
    expect(costTitle(3.4123)).toBeUndefined();
  });
});

describe('durationPhrase', () => {
  it('matches the clock the terminal prints', () => {
    expect(durationPhrase(842_000)).toBe('14m02s');
    expect(durationPhrase(4_888)).toBe('4s');
    expect(durationPhrase(3_720_000)).toBe('1h02m');
  });

  it('does not say a run took no time when it took some', () => {
    expect(durationPhrase(900)).toBe('0s');
    expect(durationPhrase(0)).toBe('0s');
    expect(durationPhrase(-5)).toBe('0s');
  });
});

describe('resumeCommand', () => {
  it('is the whole command, so what is read is what is copied', () => {
    expect(resumeCommand('claude', 'abc-123')).toBe('claude --resume abc-123');
    expect(resumeCommand('codex', 'abc-123')).toBe('codex exec resume abc-123');
    expect(resumeCommand('grok', 'abc-123')).toBe('grok -r abc-123');
    expect(resumeCommand('ollama', 'abc-123')).toBe(
      'codex exec resume --oss --local-provider ollama abc-123',
    );
  });

  it('is null for an agent the table does not recognise, or none at all', () => {
    expect(resumeCommand('cursor', 'abc-123')).toBeNull();
    expect(resumeCommand(null, 'abc-123')).toBeNull();
  });
});

describe('playbookSourcePhrase', () => {
  it('names the board-wide table', () => {
    expect(playbookSourcePhrase(entry({ playbookSource: 'board' }))).toBe('playbooks from the board-wide table');
  });

  it("names the project's own table row", () => {
    expect(playbookSourcePhrase(entry({ playbookSource: 'project' }))).toBe(
      "playbooks from this project's own table row",
    );
  });

  it('names the trunk and the short sha for a file-sourced row with both', () => {
    expect(
      playbookSourcePhrase(
        entry({ playbookSource: 'file', playbookFileTrunk: 'main', playbookFileSha: 'abcdef0123456789' }),
      ),
    ).toBe('playbooks from .hatch/playbooks.yaml on main at abcdef0');
  });

  it('says nothing rather than a half sentence when a file-sourced row is missing the trunk', () => {
    expect(
      playbookSourcePhrase(
        entry({ playbookSource: 'file', playbookFileTrunk: null, playbookFileSha: 'abcdef0123456789' }),
      ),
    ).toBeNull();
  });

  it('says nothing rather than a half sentence when a file-sourced row is missing the sha', () => {
    expect(
      playbookSourcePhrase(entry({ playbookSource: 'file', playbookFileTrunk: 'main', playbookFileSha: null })),
    ).toBeNull();
  });

  it('says nothing for a row with no source at all - an older runner, or a hop', () => {
    expect(playbookSourcePhrase(entry({ playbookSource: null }))).toBeNull();
  });
});

describe('transitionPhrase', () => {
  it('names both columns, resolved against the board', () => {
    expect(transitionPhrase(entry({ playbookFromStatusId: 1, playbookToStatusId: 2 }), statuses)).toBe(
      'To Do → In Review',
    );
  });

  it('says nothing for a row with no transition at all - an older runner', () => {
    expect(
      transitionPhrase(entry({ playbookFromStatusId: null, playbookToStatusId: null }), statuses),
    ).toBeNull();
  });

  it('falls back to the raw id for a column the board no longer carries', () => {
    expect(transitionPhrase(entry({ playbookFromStatusId: 999, playbookToStatusId: 2 }), statuses)).toBe(
      '999 → In Review',
    );
  });
});

describe('modelEffortPhrase', () => {
  const ran = { playbookModel: 'sonnet', playbookEffort: 'medium' };
  const fromRow = { modelFrom: 'row', effortFrom: 'row', rowModel: 'sonnet', rowEffort: 'medium' } as const;
  const phrase = (over: Partial<WorkLogEntry> = {}) => modelEffortPhrase(entry({ ...ran, ...fromRow, ...over }));

  it('names one source once where both halves share it', () => {
    expect(phrase()).toBe('sonnet/medium (playbook row)');
  });

  it('names each half where a pick lowered one, with the pick, who set it and the row', () => {
    expect(phrase({ playbookModel: 'haiku', modelFrom: 'pick', pickSide: 'coding', pickBy: 'Bo Perigee' })).toBe(
      'haiku (coding pick by Bo Perigee, row: sonnet) · medium (playbook row)',
    );
  });

  it('leaves off the setter where the pick did not say', () => {
    expect(phrase({ playbookEffort: 'low', effortFrom: 'pick', pickSide: 'planning' })).toBe(
      'sonnet (playbook row) · low (planning pick, row: medium)',
    );
  });

  it.each([
    ['override', 'override'],
    ['trunk', 'trunk-bug setting'],
    ['local', 'local model'],
    ['flag', 'runner flag'],
  ] as const)('says %s set it', (from, words) => {
    expect(phrase({ playbookModel: 'opus', modelFrom: from })).toBe(
      `opus (${words}, row: sonnet) · medium (playbook row)`,
    );
  });

  it('leaves off the row where its value is what ran', () => {
    expect(phrase({ modelFrom: 'override', effortFrom: 'override' })).toBe('sonnet/medium (override)');
  });

  it('reads an older row as unknown, never as the playbook row', () => {
    expect(modelEffortPhrase(entry({ playbookModel: 'opus', playbookEffort: 'high' }))).toBe(
      'opus/high (source unknown)',
    );
  });

  it('says nothing for a row with neither a model nor an effort', () => {
    expect(modelEffortPhrase(entry({ playbookModel: null, playbookEffort: null }))).toBeNull();
  });
});

describe('outcomePhrase', () => {
  it('says nothing for a row with no outcome', () => {
    expect(outcomePhrase(entry({ outcome: null, reason: null }))).toBeNull();
  });

  it('says nothing about a reason with no outcome', () => {
    expect(outcomePhrase(entry({ outcome: null, reason: 'quiet' }))).toBeNull();
  });

  it('names an outcome that has no reason', () => {
    expect(outcomePhrase(entry({ outcome: 'worked', reason: null }))).toBe('worked');
    expect(outcomePhrase(entry({ outcome: 'dropped', reason: null }))).toBe('dropped');
  });

  it.each(['quiet', 'run-time', 'error'])('joins a dropped outcome to its %s reason', (reason) => {
    expect(outcomePhrase(entry({ outcome: 'dropped', reason }))).toBe(`dropped - ${reason}`);
  });

  it('does not draw a reason on an outcome other than dropped', () => {
    expect(outcomePhrase(entry({ outcome: 'worked', reason: 'quiet' }))).toBe('worked');
  });
});

describe('readsLabel', () => {
  const reads = (n: number) => Array.from({ length: n }, (_, i) => ({ path: `src/file${i}.ts`, count: n - i }));

  it('is singular for one path', () => {
    expect(readsLabel(reads(1))).toBe('Read 1 path');
  });

  it('is plural for several', () => {
    expect(readsLabel(reads(12))).toBe('Read 12 paths');
  });
});

describe('playbookFileShowCommand', () => {
  it('is the full sha, not shortened, since this is what actually runs', () => {
    expect(playbookFileShowCommand('abcdef0123456789')).toBe('git show abcdef0123456789:.hatch/playbooks.yaml');
  });
});

describe('entryMark', () => {
  it('is null on an ordinary entry', () => {
    expect(entryMark(entry())).toBeNull();
  });

  it('marks a session that never said what it did', () => {
    expect(entryMark(entry({ described: false, title: null, summary: null }))).toBe('undescribed');
  });

  it('marks an errored session, and says so even when it also said nothing', () => {
    expect(entryMark(entry({ isError: true }))).toBe('error');
    expect(entryMark(entry({ isError: true, described: false, title: null }))).toBe('error');
  });
});

describe('entryTitle', () => {
  it('is the title when there is one', () => {
    expect(entryTitle(entry())).toBe('Wired the battery into the nav');
  });

  it('names the undescribed entry rather than leaving a blank', () => {
    expect(entryTitle(entry({ described: false, title: null }))).toBe('A session that did not say what it did');

    // Described but empty is the server disagreeing with itself; the client
    // still draws something readable.
    expect(entryTitle(entry({ described: true, title: '' }))).toBe('A session that did not say what it did');
  });
});

describe('showsWorkLog', () => {
  it('draws nothing at all for an issue with no sessions anywhere beneath it', () => {
    expect(showsWorkLog(null)).toBe(false);
    expect(showsWorkLog(log({ entries: [], totals: totals({ sessions: 0, totalTokens: 0 }) }))).toBe(false);
  });

  it('draws for an epic whose stories cost money and which has no session of its own', () => {
    expect(showsWorkLog(log({ entries: [], own: totals({ sessions: 0 }), totals: totals({ sessions: 4 }) }))).toBe(
      true,
    );
  });

  it('draws for an issue with entries of its own', () => {
    expect(showsWorkLog(log())).toBe(true);
  });
});

describe('the sentences the totals say', () => {
  it('reads the subtree, in tokens first and dollars second', () => {
    expect(totalsPhrase(totals({ sessions: 3, totalTokens: 1_400_000, costUsd: 3.41 }))).toBe(
      '3 sessions · 1.4M tokens · $3.41',
    );
  });

  it('appends the unpriced count when some of the subtree reported no price', () => {
    expect(
      totalsPhrase(totals({ sessions: 3, totalTokens: 1_400_000, costUsd: 3.41, unpricedSessions: 2 })),
    ).toBe('3 sessions · 1.4M tokens · $3.41 · 2 unpriced');
  });

  it('drops the money entirely when none of the subtree was priced', () => {
    expect(
      totalsPhrase(totals({ sessions: 3, totalTokens: 1_400_000, costUsd: 0, unpricedSessions: 3 })),
    ).toBe('3 sessions · 1.4M tokens · 3 unpriced');
  });

  it('says session, singular, at one', () => {
    expect(totalsPhrase(totals({ sessions: 1 }))).toContain('1 session ·');
  });

  it('says when the subtree cost more than the issue itself did', () => {
    const epic = log({ own: totals({ sessions: 1, totalTokens: 20_000 }), totals: totals({ sessions: 4 }) });

    expect(hasDescendantSpend(epic)).toBe(true);
    expect(ownPhrase(epic)).toBe('20k of it on this issue itself');
  });

  it('says so plainly when an epic has spent nothing of its own', () => {
    const epic = log({ entries: [], own: totals({ sessions: 0, totalTokens: 0 }), totals: totals({ sessions: 4 }) });

    expect(hasDescendantSpend(epic)).toBe(true);
    expect(ownPhrase(epic)).toBe('none of it on this issue itself');
  });

  it('says nothing extra when every session belongs to this issue', () => {
    expect(hasDescendantSpend(log())).toBe(false);
  });

  it('counts the errors, or stays quiet', () => {
    expect(errorPhrase(totals())).toBeNull();
    expect(errorPhrase(totals({ errors: 1 }))).toBe('1 session ended with an error');
    expect(errorPhrase(totals({ errors: 2 }))).toBe('2 sessions ended with an error');
  });
});

describe('modelRunPhrase', () => {
  const digest = '1a2b3c4d5e6f7a8b9c0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6b7c8d9e0f1a2b';

  it('names a cloud session model and nothing more', () => {
    const phrase = modelRunPhrase(entry({ dispatchModel: 'sonnet', modelPlacement: 'cloud' }));
    expect(phrase).toBe('Ran on sonnet');
  });

  it('says a local session ran locally and shows the short digest', () => {
    const phrase = modelRunPhrase(entry({ dispatchModel: 'gemma3:4b', modelPlacement: 'local', modelDigest: digest }));
    expect(phrase).toBe('Ran locally on gemma3:4b, digest 1a2b3c4d5e6f');
  });

  it('says a local session ran locally when the server reported no digest', () => {
    expect(modelRunPhrase(entry({ dispatchModel: 'gemma3:4b', modelPlacement: 'local' }))).toBe(
      'Ran locally on gemma3:4b',
    );
  });

  it('says a fallback session fell back, and shows no digest', () => {
    const phrase = modelRunPhrase(entry({ dispatchModel: 'sonnet', modelPlacement: 'fallback' }));
    expect(phrase).toContain('Fell back to sonnet');
    expect(phrase).not.toContain('digest');
  });

  it('says nothing for a row written before the placement was recorded', () => {
    expect(modelRunPhrase(entry({ dispatchModel: null, modelPlacement: null }))).toBeNull();
    expect(modelRunPhrase(entry({ dispatchModel: 'sonnet', modelPlacement: null }))).toBeNull();
  });

  it('falls back to the playbook model when dispatch named none', () => {
    expect(modelRunPhrase(entry({ playbookModel: 'opus', modelPlacement: 'cloud' }))).toBe('Ran on opus');
  });
});

describe('shortDigest', () => {
  it('keeps the first twelve characters', () => {
    expect(shortDigest('1a2b3c4d5e6f7a8b9c0d')).toBe('1a2b3c4d5e6f');
  });

  it('does not count a sha256: prefix', () => {
    expect(shortDigest('sha256:1a2b3c4d5e6f7a8b9c0d')).toBe('1a2b3c4d5e6f');
  });
});
