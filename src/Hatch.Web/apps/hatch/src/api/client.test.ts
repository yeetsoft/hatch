import { afterEach, describe, expect, it, vi } from 'vitest';
import type { Issue, Runner, Status } from '../types';
import {
  getBoardCards,
  getIssue,
  getBoard,
  getBoardTrimmed,
  addCapability,
  addPitch,
  addPitchVerdict,
  getPitch,
  getPitches,
  getPitchSources,
  confirmChatLink,
  createChatWorkspace,
  deleteChatLink,
  editCapability,
  getChatLinks,
  getChatMembers,
  getChatSuggestion,
  getMyChat,
  linkChatMember,
  moveCapabilities,
  removeCapability,
  setChatLinkSwitches,
  unlinkChat,
  createRunner,
  deleteChatWorkspace,
  getChatDelivery,
  getChatManifest,
  getChatWorkspaces,
  replaceChatToken,
  setChatAppToken,
  setChatFilingColumn,
  removeChatAppToken,
  getActivity,
  getAllRunners,
  getRunnerByName,
  getRunners,
  getAttachments,
  getAuthMe,
  getActivityReport,
  getChangelogReport,
  getAmbitionProgress,
  getAmbitionRow,
  getAmbitions,
  getBallot,
  getBoardHealth,
  getPlan,
  getQueue,
  getTimeline,
  getTimeSplit,
  getCumulativeFlow,
  getWorkLogHistory,
  getWorkLogSessions,
  liftRunnerOmission,
  omitRunner,
  putIssueServes,
  orderRunner,
  orderRunnerSession,
  patchRunnerSession,
  pauseAllSessions,
  putRunnerRefusedModels,
  rotateRunner,
  revokeRunner,
  searchIssues,
  getIssueQuestions,
  getKnownFailures,
  recordKnownFailure,
  retireKnownFailure,
  overturnQuestion,
  promoteQuestion,
  setQuestionLevel,
  setRunnerOwner,
  stopAllSessions,
  suggestRunnerName,
  setStatusRunnerTags,
  uploadAttachment,
  withdrawOrder,
  withdrawSessionOrder,
} from './client';

/** What the reads that carry `humanWorkState` send, in this machine's zone. */
const OFFSET = `offsetMinutes=${-new Date().getTimezoneOffset()}`;

const status: Status = {
  id: 7,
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
  runnerTags: ['breakdown', 'macos'],
  color: '#888888',
};

describe('setStatusRunnerTags', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('PUTs the tags to the column and returns the column', async () => {
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(status), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    const result = await setStatusRunnerTags(7, { tags: ['breakdown', 'macos'] });

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/statuses/7/runner-tags',
      expect.objectContaining({ method: 'PUT', body: '{"tags":["breakdown","macos"]}' }),
    );
    expect(result).toEqual(status);
  });
});

describe('runner orders', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('POSTs the order to the runner and returns the runner', async () => {
    const held = { name: 'here:/checkouts/one' } as Runner;
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(held), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    const result = await orderRunner('here:/checkouts/one', { kind: 'work', key: 'HA-12' });

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/runners/here%3A%2Fcheckouts%2Fone/order',
      expect.objectContaining({ method: 'POST', body: '{"kind":"work","key":"HA-12"}' }),
    );
    expect(result).toEqual(held);
  });

  it('DELETEs the order and tolerates the empty answer', async () => {
    const fetchMock = vi.fn(async () => new Response(null, { status: 204 }));
    vi.stubGlobal('fetch', fetchMock);

    await expect(withdrawOrder('here:/checkouts/one')).resolves.toBeUndefined();

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/runners/here%3A%2Fcheckouts%2Fone/order',
      expect.objectContaining({ method: 'DELETE' }),
    );
  });
});

describe('capability writes', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('POSTs the statement and how-to-tell line to add one', async () => {
    const fetchMock = vi.fn(async () => new Response('{}', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await addCapability('AER-1', { statement: 'a', howToTell: 'b' });

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/issues/AER-1/capabilities',
      expect.objectContaining({ method: 'POST', body: '{"statement":"a","howToTell":"b"}' }),
    );
  });

  it('PATCHes the id with what changed', async () => {
    const fetchMock = vi.fn(async () => new Response('{}', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await editCapability('AER-1', 5, { statement: 'a' });

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/issues/AER-1/capabilities/5',
      expect.objectContaining({ method: 'PATCH', body: '{"statement":"a"}' }),
    );
  });

  it('PUTs the order', async () => {
    const fetchMock = vi.fn(async () => new Response('[]', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await moveCapabilities('AER-1', [2, 1]);

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/issues/AER-1/capabilities/order',
      expect.objectContaining({ method: 'PUT', body: '{"ids":[2,1]}' }),
    );
  });

  it('DELETEs the id and tolerates the empty answer', async () => {
    const fetchMock = vi.fn(async () => new Response(null, { status: 204 }));
    vi.stubGlobal('fetch', fetchMock);

    await expect(removeCapability('AER-1', 5)).resolves.toBeUndefined();

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/issues/AER-1/capabilities/5',
      expect.objectContaining({ method: 'DELETE' }),
    );
  });
});

describe('getAuthMe', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('reads null off a 401, the wall-off shape, rather than the generic refusal every other call means it as', async () => {
    const fetchMock = vi.fn(async () => new Response(null, { status: 401 }));
    vi.stubGlobal('fetch', fetchMock);

    await expect(getAuthMe()).resolves.toBeNull();
    expect(fetchMock).toHaveBeenCalledWith('/api/auth/me', expect.anything());
  });

  it('reads the grant off a 200', async () => {
    const me = { grantId: 'g1', personId: null };
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(me), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await expect(getAuthMe()).resolves.toEqual(me);
  });
});

describe('runners page calls', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  const answering = (body: unknown) => {
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(body), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);
    return fetchMock;
  };
  const empty = () => {
    const fetchMock = vi.fn(async () => new Response(null, { status: 204 }));
    vi.stubGlobal('fetch', fetchMock);
    return fetchMock;
  };

  it('getAllRunners GETs /api/runners without ended sessions and with no live flag', async () => {
    const rows = [{ name: 'Gone' }] as Runner[];
    const fetchMock = answering(rows);

    await expect(getAllRunners()).resolves.toEqual(rows);

    expect(fetchMock).toHaveBeenCalledWith('/api/runners?ended=false', expect.objectContaining({}));
  });

  it('getRunnerByName GETs one runner whole, its name escaped', async () => {
    const row = { name: 'Quill Two' } as Runner;
    const fetchMock = answering(row);

    await expect(getRunnerByName('Quill Two')).resolves.toEqual(row);

    expect(fetchMock).toHaveBeenCalledWith('/api/runners/Quill%20Two', expect.objectContaining({}));
  });

  it('getRunners GETs the live runners without ended sessions', async () => {
    const rows = [{ name: 'Live' }] as Runner[];
    const fetchMock = answering(rows);

    await expect(getRunners()).resolves.toEqual(rows);

    expect(fetchMock).toHaveBeenCalledWith('/api/runners?live=true&ended=false', expect.objectContaining({}));
  });

  it('suggestRunnerName GETs suggest-name and reads the bare string', async () => {
    const fetchMock = answering('Data');

    await expect(suggestRunnerName()).resolves.toBe('Data');

    expect(fetchMock).toHaveBeenCalledWith('/api/runners/suggest-name', expect.objectContaining({}));
  });

  it('createRunner POSTs the request and returns the minted runner', async () => {
    const minted = { runner: { name: 'Data' }, secret: 'hatch_ak_x' };
    const fetchMock = answering(minted);

    await expect(createRunner({ name: 'Data', ownerPersonId: 'p1' })).resolves.toEqual(minted);

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/runners',
      expect.objectContaining({ method: 'POST', body: '{"name":"Data","ownerPersonId":"p1"}' }),
    );
  });

  it('rotateRunner POSTs to the named runner, escaped, and returns the minted runner', async () => {
    const minted = { runner: { name: 'here:/x' }, secret: 'hatch_ak_new' };
    const fetchMock = answering(minted);

    await expect(rotateRunner('here:/x')).resolves.toEqual(minted);

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/runners/here%3A%2Fx/rotate',
      expect.objectContaining({ method: 'POST' }),
    );
  });

  it('revokeRunner POSTs to the named runner, escaped', async () => {
    const fetchMock = empty();

    await revokeRunner('here:/x');

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/runners/here%3A%2Fx/revoke',
      expect.objectContaining({ method: 'POST' }),
    );
  });

  it('setRunnerOwner PUTs the owner, null clearing it', async () => {
    const fetchMock = empty();

    await setRunnerOwner('here:/x', null);

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/runners/here%3A%2Fx/owner',
      expect.objectContaining({ method: 'PUT', body: '{"personId":null}' }),
    );
  });

  it('patchRunnerSession PATCHes the one session and returns the runner', async () => {
    const runner = { name: 'here:/x' } as Runner;
    const fetchMock = answering(runner);

    await expect(patchRunnerSession('here:/x', 7, { state: 'paused' })).resolves.toEqual(runner);

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/runners/here%3A%2Fx/sessions/7',
      expect.objectContaining({ method: 'PATCH', body: '{"state":"paused"}' }),
    );
  });

  it('putRunnerRefusedModels PUTs the whole list to the runner and returns the runner', async () => {
    const runner = { name: 'here:/x' } as Runner;
    const fetchMock = answering(runner);

    await expect(putRunnerRefusedModels('here:/x', ['fable', 'claude-opus-5'])).resolves.toEqual(runner);

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/runners/here%3A%2Fx/refused-models',
      expect.objectContaining({ method: 'PUT', body: '{"models":["fable","claude-opus-5"]}' }),
    );
  });

  it('orderRunnerSession POSTs the order to the one session and returns the runner', async () => {
    const runner = { name: 'here:/x' } as Runner;
    const fetchMock = answering(runner);

    await expect(orderRunnerSession('here:/x', 7, { kind: 'work', key: 'HA-12' })).resolves.toEqual(runner);

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/runners/here%3A%2Fx/sessions/7/order',
      expect.objectContaining({ method: 'POST', body: '{"kind":"work","key":"HA-12"}' }),
    );
  });

  it('withdrawSessionOrder DELETEs the session order and tolerates the empty answer', async () => {
    const fetchMock = empty();

    await expect(withdrawSessionOrder('here:/x', 7)).resolves.toBeUndefined();

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/runners/here%3A%2Fx/sessions/7/order',
      expect.objectContaining({ method: 'DELETE' }),
    );
  });

  it('pauseAllSessions POSTs to pause-all', async () => {
    const fetchMock = empty();

    await expect(pauseAllSessions('here:/x')).resolves.toBeUndefined();

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/runners/here%3A%2Fx/pause-all',
      expect.objectContaining({ method: 'POST' }),
    );
  });

  it('stopAllSessions POSTs to stop-all', async () => {
    const fetchMock = empty();

    await expect(stopAllSessions('here:/x')).resolves.toBeUndefined();

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/runners/here%3A%2Fx/stop-all',
      expect.objectContaining({ method: 'POST' }),
    );
  });
});

describe('omitRunner', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('PUTs the reason, escaping a slash in the runner name', async () => {
    const issue = { key: 'HA-12' } as Issue;
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(issue), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    const result = await omitRunner('HA-12', 'host:/checkouts/one', { reason: 'too risky' });

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/issues/HA-12/omitted-runners/host%3A%2Fcheckouts%2Fone',
      expect.objectContaining({ method: 'PUT', body: '{"reason":"too risky"}' }),
    );
    expect(result).toEqual(issue);
  });
});

describe('putIssueServes', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('PUTs the whole set as capabilityIds and returns the rows', async () => {
    const rows = [{ ambitionKey: 'AER-1', capabilityId: 1, position: 1, statement: 'a', state: 'holds', projectKey: 'AER' }];
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(rows), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    const result = await putIssueServes('AER-2', [1, 3]);

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/issues/AER-2/serves',
      expect.objectContaining({ method: 'PUT', body: '{"capabilityIds":[1,3]}' }),
    );
    expect(result).toEqual(rows);
  });

  it('escapes a slash in the key', async () => {
    const fetchMock = vi.fn(async () => new Response('[]', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await putIssueServes('AER/2', []);

    expect(fetchMock).toHaveBeenCalledWith('/api/issues/AER%2F2/serves', expect.objectContaining({ method: 'PUT' }));
  });
});

describe('liftRunnerOmission', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('DELETEs the omission, escaping a slash in the runner name', async () => {
    const issue = { key: 'HA-12' } as Issue;
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(issue), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    const result = await liftRunnerOmission('HA-12', 'host:/checkouts/one');

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/issues/HA-12/omitted-runners/host%3A%2Fcheckouts%2Fone',
      expect.objectContaining({ method: 'DELETE' }),
    );
    expect(result).toEqual(issue);
  });
});

describe('getChangelogReport', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  const urlOf = async (query: Parameters<typeof getChangelogReport>[0]) => {
    const fetchMock = vi.fn(async () => new Response('{}', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await getChangelogReport(query);

    return (fetchMock.mock.calls[0] as unknown[])[0];
  };

  it('sends the level and offset alone when nothing else is set', async () => {
    expect(await urlOf({ level: 'story', offsetMinutes: 0 })).toBe(
      '/api/reports/changelog?level=story&offsetMinutes=0',
    );
  });

  it('sends every field, repeating projectId once per id', async () => {
    const url = await urlOf({
      from: '2026-10-01T00:00:00.000Z',
      to: '2026-11-01T00:00:00.000Z',
      projectId: [3, 5],
      bucket: 'week',
      level: 'epic',
      loose: true,
      offsetMinutes: -300,
    });

    expect(url).toBe(
      '/api/reports/changelog?from=2026-10-01T00%3A00%3A00.000Z&to=2026-11-01T00%3A00%3A00.000Z' +
        '&projectId=3&projectId=5&bucket=week&level=epic&offsetMinutes=-300&loose=true',
    );
  });

  it('leaves off a false loose, an empty from and a null bucket', async () => {
    expect(
      await urlOf({ loose: false, from: '', bucket: null, projectId: [], level: 'story', offsetMinutes: 60 }),
    ).toBe('/api/reports/changelog?level=story&offsetMinutes=60');
  });
});

describe('getBoardHealth', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  const urlOf = async (query: Parameters<typeof getBoardHealth>[0]) => {
    const fetchMock = vi.fn(async () => new Response('{}', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await getBoardHealth(query);

    return (fetchMock.mock.calls[0] as unknown[])[0];
  };

  it('sends the window and repeats project once per key', async () => {
    expect(await urlOf({ window: '8h', project: ['AER', 'FIL'] })).toBe(
      '/api/board/health?window=8h&project=AER&project=FIL',
    );
  });

  it('sends the window alone when no project is set', async () => {
    expect(await urlOf({ window: '24h' })).toBe('/api/board/health?window=24h');
  });

  it('sends nothing when neither is set, or both are empty', async () => {
    expect(await urlOf({})).toBe('/api/board/health');
    expect(await urlOf({ window: null, project: [] })).toBe('/api/board/health');
    expect(await urlOf({ window: '', project: null })).toBe('/api/board/health');
  });
});

describe('getActivityReport', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  const urlOf = async (query: Parameters<typeof getActivityReport>[0]) => {
    const fetchMock = vi.fn(async () => new Response('{}', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await getActivityReport(query);

    return (fetchMock.mock.calls[0] as unknown[])[0];
  };

  it('sends the actor, offset and gap/lead alone when nothing else is set', async () => {
    expect(await urlOf({ actor: 'Ada', offsetMinutes: 0, gap: 30, lead: 15 })).toBe(
      '/api/reports/activity?actor=Ada&offsetMinutes=0&gap=30&lead=15',
    );
  });

  it('sends every field, repeating projectId once per id', async () => {
    const url = await urlOf({
      actor: 'Ada',
      from: '2026-10-01T00:00:00.000Z',
      to: '2026-11-01T00:00:00.000Z',
      projectId: [3, 5],
      offsetMinutes: -300,
      window: 7,
      gap: 45,
      lead: 20,
    });

    expect(url).toBe(
      '/api/reports/activity?actor=Ada&from=2026-10-01T00%3A00%3A00.000Z&to=2026-11-01T00%3A00%3A00.000Z' +
        '&projectId=3&projectId=5&offsetMinutes=-300&window=7&gap=45&lead=20',
    );
  });

  it('encodes an actor with spaces and an ampersand, and leaves off empty fields', async () => {
    expect(
      await urlOf({
        actor: 'Rall & Co runner',
        from: '',
        to: null,
        projectId: [],
        offsetMinutes: 60,
        window: null,
        gap: 30,
        lead: 15,
      }),
    ).toBe('/api/reports/activity?actor=Rall+%26+Co+runner&offsetMinutes=60&gap=30&lead=15');
  });

  it('always sends the offset, and the window only when set', async () => {
    expect(await urlOf({ actor: 'Ada', offsetMinutes: 330, gap: 30, lead: 15 })).toContain('offsetMinutes=330');
    expect(await urlOf({ actor: 'Ada', offsetMinutes: 0, gap: 30, lead: 15 })).not.toContain('window');
    expect(await urlOf({ actor: 'Ada', offsetMinutes: 0, window: 3, gap: 30, lead: 15 })).toContain('&window=3');
  });

  it('sends includeKeys only when true', async () => {
    expect(await urlOf({ actor: 'Ada', offsetMinutes: 0, includeKeys: true, gap: 30, lead: 15 })).toContain('&includeKeys=true');
    expect(await urlOf({ actor: 'Ada', offsetMinutes: 0, includeKeys: false, gap: 30, lead: 15 })).not.toContain('includeKeys');
    expect(await urlOf({ actor: 'Ada', offsetMinutes: 0, gap: 30, lead: 15 })).not.toContain('includeKeys');
  });
});

describe('getActivity', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  const urlOf = async (query: Parameters<typeof getActivity>[0]) => {
    const fetchMock = vi.fn(async () => new Response('{}', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await getActivity(query);

    return (fetchMock.mock.calls[0] as unknown[])[0];
  };

  it('sends no query string when nothing is set', async () => {
    expect(await urlOf({})).toBe('/api/activity');
  });

  it('keeps limit and offset as they were, and repeats projectId once per id after them', async () => {
    expect(await urlOf({ limit: 20, offset: 40, projectId: [3, 5] })).toBe(
      '/api/activity?limit=20&offset=40&projectId=3&projectId=5',
    );
    expect(await urlOf({ projectId: [3, 5] })).toBe('/api/activity?projectId=3&projectId=5');
  });

  it('treats an empty or null projectId as none', async () => {
    expect(await urlOf({ projectId: [] })).toBe('/api/activity');
    expect(await urlOf({ projectId: null })).toBe('/api/activity');
    expect(await urlOf({ limit: 20, projectId: null })).toBe('/api/activity?limit=20');
  });
});

describe('getWorkLogSessions', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  const urlOf = async (query: Parameters<typeof getWorkLogSessions>[0]) => {
    const fetchMock = vi.fn(async () => new Response('{}', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await getWorkLogSessions(query);

    return (fetchMock.mock.calls[0] as unknown[])[0];
  };

  const range = { from: '2026-10-01T00:00:00.000Z', to: '2026-11-01T00:00:00.000Z' };
  const base = '/api/work-log/sessions?from=2026-10-01T00%3A00%3A00.000Z&to=2026-11-01T00%3A00%3A00.000Z';

  it('builds today\'s URL without a projectId, leaving out null fields', async () => {
    expect(await urlOf(range)).toBe(base);
    expect(await urlOf({ ...range, ancestorKey: null, sort: 'tokens', limit: 5 })).toBe(base + '&sort=tokens&limit=5');
  });

  it('sends top when it is asked for and leaves it out when it is not', async () => {
    expect(await urlOf({ ...range, sort: 'ended', limit: 100, top: 5 })).toBe(base + '&sort=ended&limit=100&top=5');
    expect(await urlOf({ ...range, top: null })).toBe(base);
    expect(await urlOf({ ...range })).toBe(base);
  });

  it('repeats projectId once per id', async () => {
    expect(await urlOf({ ...range, projectId: [3, 5] })).toBe(base + '&projectId=3&projectId=5');
  });

  it('treats an empty or null projectId as none', async () => {
    expect(await urlOf({ ...range, projectId: [] })).toBe(base);
    expect(await urlOf({ ...range, projectId: null })).toBe(base);
  });
});

describe('getWorkLogHistory', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  const urlOf = async (query: Parameters<typeof getWorkLogHistory>[0]) => {
    const fetchMock = vi.fn(async () => new Response('{}', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await getWorkLogHistory(query);

    return (fetchMock.mock.calls[0] as unknown[])[0];
  };

  const range = { from: '2026-10-01T00:00:00.000Z', to: '2026-11-01T00:00:00.000Z', offsetMinutes: -300 };
  const base =
    '/api/work-log/history?from=2026-10-01T00%3A00%3A00.000Z&to=2026-11-01T00%3A00%3A00.000Z&offsetMinutes=-300';

  it('builds today\'s URL without a projectId, leaving out null fields', async () => {
    expect(await urlOf(range)).toBe(base);
    expect(await urlOf({ ...range, ancestorKey: null })).toBe(base);
  });

  it('repeats projectId once per id, after the other fields', async () => {
    expect(await urlOf({ ...range, projectId: [3, 5] })).toBe(base + '&projectId=3&projectId=5');
  });

  it('treats an empty or null projectId as none', async () => {
    expect(await urlOf({ ...range, projectId: [] })).toBe(base);
    expect(await urlOf({ ...range, projectId: null })).toBe(base);
  });
});

describe('getPlan', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  const urlOf = async (projectId?: number | number[]) => {
    const fetchMock = vi.fn(async () => new Response('{}', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await getPlan(projectId);

    return (fetchMock.mock.calls[0] as unknown[])[0];
  };

  it('sends no query string with no projectId', async () => {
    expect(await urlOf()).toBe('/api/plan');
  });

  it('sends one projectId, as a single value', async () => {
    expect(await urlOf(3)).toBe('/api/plan?projectId=3');
  });

  it('repeats projectId once per id, given a list', async () => {
    expect(await urlOf([3, 5])).toBe('/api/plan?projectId=3&projectId=5');
  });

  it('treats an empty list as none', async () => {
    expect(await urlOf([])).toBe('/api/plan');
  });
});

describe('getAmbitions', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  const urlOf = async (projectId?: number | number[]) => {
    const fetchMock = vi.fn(async () => new Response('[]', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await getAmbitions(projectId);

    return (fetchMock.mock.calls[0] as unknown[])[0];
  };

  it('sends no query string with no projectId', async () => {
    expect(await urlOf()).toBe('/api/ambitions');
  });

  it('sends one projectId, as a single value', async () => {
    expect(await urlOf(3)).toBe('/api/ambitions?projectId=3');
  });

  it('repeats projectId once per id, given a list', async () => {
    expect(await urlOf([3, 5])).toBe('/api/ambitions?projectId=3&projectId=5');
  });

  it('treats an empty list as none', async () => {
    expect(await urlOf([])).toBe('/api/ambitions');
  });
});

describe('getAmbitionRow', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('sends the key as a query string and returns the one row', async () => {
    const row = { key: 'HA-12' };
    const fetchMock = vi.fn(async () => new Response(JSON.stringify([row]), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    const result = await getAmbitionRow('HA-12');

    expect((fetchMock.mock.calls[0] as unknown[])[0]).toBe('/api/ambitions?key=HA-12');
    expect(result).toEqual(row);
  });

  it('returns null for an empty answer', async () => {
    const fetchMock = vi.fn(async () => new Response('[]', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    expect(await getAmbitionRow('HA-12')).toBeNull();
  });
});

describe('getAmbitionProgress', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('sends the key and the reader\'s offset, with no period, and returns the one row', async () => {
    const row = { key: 'HA-12' };
    const fetchMock = vi.fn(async () => new Response(JSON.stringify([row]), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    const result = await getAmbitionProgress('HA-12');
    const offset = -new Date().getTimezoneOffset();

    expect((fetchMock.mock.calls[0] as unknown[])[0]).toBe(`/api/ambitions/progress?key=HA-12&offsetMinutes=${offset}`);
    expect(result).toEqual(row);
  });

  it('returns null for an empty answer', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => new Response('[]', { status: 200 })));

    expect(await getAmbitionProgress('HA-12')).toBeNull();
  });
});

describe('getBallot', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  const urlOf = async (projectId?: number | number[]) => {
    const fetchMock = vi.fn(async () => new Response('{"roots":[]}', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await getBallot(projectId);

    return (fetchMock.mock.calls[0] as unknown[])[0];
  };

  it('sends no query string with no projectId', async () => {
    expect(await urlOf()).toBe('/api/ballot');
  });

  it('sends one projectId, as a single value', async () => {
    expect(await urlOf(3)).toBe('/api/ballot?projectId=3');
  });

  it('repeats projectId once per id, given a list', async () => {
    expect(await urlOf([3, 5])).toBe('/api/ballot?projectId=3&projectId=5');
  });

  it('treats an empty list as none', async () => {
    expect(await urlOf([])).toBe('/api/ballot');
  });
});

describe('the category on the reports', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  const urlOf = async (read: () => Promise<unknown>) => {
    const fetchMock = vi.fn(async () => new Response('{}', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await read();

    return (fetchMock.mock.calls[0] as unknown[])[0];
  };

  it('sends the category to the time split, and nothing for Any', async () => {
    expect(await urlOf(() => getTimeSplit({ type: 'story', category: 'bug' }))).toBe(
      '/api/reports/time-split?type=story&category=bug',
    );
    expect(await urlOf(() => getTimeSplit({ category: null }))).toBe('/api/reports/time-split');
  });

  it('sends the category to the cumulative flow, and nothing for Any', async () => {
    expect(await urlOf(() => getCumulativeFlow({ project: ['HA'], category: 'feature' }))).toBe(
      '/api/reports/cumulative-flow?project=HA&category=feature',
    );
    expect(await urlOf(() => getCumulativeFlow({ category: null }))).toBe('/api/reports/cumulative-flow');
  });
});

describe('getTimeline', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  const urlOf = async (query: Parameters<typeof getTimeline>[0]) => {
    const fetchMock = vi.fn(async () => new Response('{}', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await getTimeline(query);

    return (fetchMock.mock.calls[0] as unknown[])[0];
  };

  it('sends no query string when nothing is set', async () => {
    expect(await urlOf({})).toBe('/api/reports/timeline');
  });

  it('sends one projectId, as a single value', async () => {
    expect(await urlOf({ projectId: 3 })).toBe('/api/reports/timeline?projectId=3');
  });

  it('repeats projectId once per id, given a list', async () => {
    expect(await urlOf({ projectId: [3, 5] })).toBe('/api/reports/timeline?projectId=3&projectId=5');
  });

  it('treats an empty or null projectId as none', async () => {
    expect(await urlOf({ projectId: [] })).toBe('/api/reports/timeline');
    expect(await urlOf({ projectId: null })).toBe('/api/reports/timeline');
  });
});

describe('searchIssues', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  const urlOf = async (filter: Parameters<typeof searchIssues>[0]) => {
    const fetchMock = vi.fn(async () => new Response('[]', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await searchIssues(filter);

    return (fetchMock.mock.calls[0] as unknown[])[0];
  };

  it('sends no query string with no filter set', async () => {
    expect(await urlOf({})).toBe(`/api/issues?${OFFSET}&limit=500&offset=0`);
  });

  it('sends one projectId, as a single value', async () => {
    expect(await urlOf({ projectId: 3 })).toBe(`/api/issues?projectId=3&${OFFSET}&limit=500&offset=0`);
  });

  it('repeats projectId once per id, given a list', async () => {
    expect(await urlOf({ projectId: [3, 5] })).toBe(`/api/issues?projectId=3&projectId=5&${OFFSET}&limit=500&offset=0`);
  });

  it('treats an empty or null projectId as none', async () => {
    expect(await urlOf({ projectId: [] })).toBe(`/api/issues?${OFFSET}&limit=500&offset=0`);
    expect(await urlOf({ projectId: null })).toBe(`/api/issues?${OFFSET}&limit=500&offset=0`);
  });

  const cardsOf = (count: number) =>
    Array.from({ length: count }, (_, i) => ({ key: `AER-${i + 1}` }));

  it('reads every page of a filter that matches more than one, in order', async () => {
    const all = cardsOf(1200);
    const fetchMock = vi.fn(async (path: string) => {
      const query = new URL(path, 'http://x').searchParams;
      const limit = Number(query.get('limit'));
      const offset = Number(query.get('offset'));
      return new Response(JSON.stringify(all.slice(offset, offset + limit)), { status: 200 });
    });
    vi.stubGlobal('fetch', fetchMock);

    const found = await searchIssues({ ancestorKey: 'AER-9' });

    expect(found.map((c) => c.key)).toEqual(all.map((c) => c.key));
    expect(fetchMock.mock.calls.map((c) => (c as unknown[])[0])).toEqual([
      `/api/issues?ancestorKey=AER-9&${OFFSET}&limit=500&offset=0`,
      `/api/issues?ancestorKey=AER-9&${OFFSET}&limit=500&offset=500`,
      `/api/issues?ancestorKey=AER-9&${OFFSET}&limit=500&offset=1000`,
    ]);
  });

  it('ends on an empty page when the matches fill whole pages', async () => {
    const all = cardsOf(1000);
    const fetchMock = vi.fn(async (path: string) => {
      const offset = Number(new URL(path, 'http://x').searchParams.get('offset'));
      return new Response(JSON.stringify(all.slice(offset, offset + 500)), { status: 200 });
    });
    vi.stubGlobal('fetch', fetchMock);

    expect(await searchIssues({})).toHaveLength(1000);
    expect(fetchMock).toHaveBeenCalledTimes(3);
  });

  it('stops after one repeated page from a server that ignores the paging', async () => {
    const everything = cardsOf(600);
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(everything), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    const found = await searchIssues({ ancestorKey: 'AER-9' });

    expect(found.map((c) => c.key)).toEqual(everything.map((c) => c.key));
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });
});

describe('uploadAttachment', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('POSTs the file as multipart under its name, with no content type of its own', async () => {
    const stored = { id: 'abc', fileName: 'shot.png', contentType: 'image/png', size: 1, createdAt: '2026-11-01T00:00:00Z' };
    const fetchMock = vi.fn(async (_path: string, _init?: RequestInit) => new Response(JSON.stringify(stored), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    const result = await uploadAttachment(new Blob(['x'], { type: 'image/png' }), 'shot.png');

    expect(fetchMock.mock.calls[0][0]).toBe('/api/attachments');
    const init = fetchMock.mock.calls[0][1]!;
    expect(init.method).toBe('POST');
    expect(init.body).toBeInstanceOf(FormData);
    const file = (init.body as FormData).get('file');
    expect(file).toBeInstanceOf(File);
    expect((file as File).name).toBe('shot.png');
    expect(init.headers).toEqual({ Accept: 'application/json' });
    expect(result).toEqual(stored);
  });

  it('carries a given projectId on the path, and leaves it off when null or omitted', async () => {
    const stored = { id: 'abc', fileName: 'shot.png', contentType: 'image/png', size: 1, createdAt: '2026-11-01T00:00:00Z' };
    const fetchMock = vi.fn(async (_path: string, _init?: RequestInit) => new Response(JSON.stringify(stored), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await uploadAttachment(new Blob(['x']), 'shot.png', 7);
    await uploadAttachment(new Blob(['x']), 'shot.png', null);
    await uploadAttachment(new Blob(['x']), 'shot.png');

    expect(fetchMock.mock.calls[0][0]).toBe('/api/attachments?projectId=7');
    expect(fetchMock.mock.calls[1][0]).toBe('/api/attachments');
    expect(fetchMock.mock.calls[2][0]).toBe('/api/attachments');
  });
});

describe('getAttachments', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('GETs the comma-joined ids and returns the parsed body', async () => {
    const found = [{ id: 'a', fileName: 'a.png', contentType: 'image/png', size: 1, createdAt: '2026-11-01T00:00:00Z' }];
    const fetchMock = vi.fn(async (_path: string, _init?: RequestInit) => new Response(JSON.stringify(found), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    const result = await getAttachments(['a', 'b']);

    expect(fetchMock.mock.calls[0][0]).toBe('/api/attachments?ids=a,b');
    expect(result).toEqual(found);
  });
});

describe('getQueue', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('asks for takers only where told to', async () => {
    const fetchMock = vi.fn(async () => new Response('[]', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await getQueue();
    await getQueue(null, true);

    const urls = fetchMock.mock.calls.map((call) => String((call as unknown[])[0]));
    expect(urls[0]).not.toContain('takers');
    expect(urls[1]).toContain('takers=true');
  });

  it('asks for no descriptions only where told to', async () => {
    const fetchMock = vi.fn(async () => new Response('[]', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await getQueue();
    await getQueue(null, true, false);

    const urls = fetchMock.mock.calls.map((call) => String((call as unknown[])[0]));
    expect(urls[0]).not.toContain('descriptions');
    expect(urls[1]).toContain('descriptions=false');
  });
});

describe('overturnQuestion', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('POSTs the answer to the overturn route and returns the body', async () => {
    const body = { question: { id: 7 }, taskKey: 'HA-13' };
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(body), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    const result = await overturnQuestion('HA-12', 7, 'Do the other thing');

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/issues/HA-12/questions/7/overturn',
      expect.objectContaining({ method: 'POST', body: '{"answer":"Do the other thing"}' }),
    );
    expect(result).toEqual(body);
  });
});

describe('promoteQuestion', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('POSTs the principle to the promote route and returns the body', async () => {
    const body = { ambitionKey: 'HA-9', principle: 'Say it plainly' };
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(body), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    const result = await promoteQuestion('HA-12', 7, 'Say it plainly');

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/issues/HA-12/questions/7/promote',
      expect.objectContaining({ method: 'POST', body: '{"principle":"Say it plainly"}' }),
    );
    expect(result).toEqual(body);
  });
});

describe('getIssueQuestions', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('adds open=false only when asked, leaving the default bare', async () => {
    const fetchMock = vi.fn(async () => new Response(JSON.stringify([]), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await getIssueQuestions('HA-12');
    await getIssueQuestions('HA-12', false);

    const urls = fetchMock.mock.calls.map((call) => String((call as unknown[])[0]));
    expect(urls[0]).toBe('/api/issues/HA-12/questions');
    expect(urls[1]).toBe('/api/issues/HA-12/questions?open=false');
  });
});

describe('setQuestionLevel', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('PUTs the level to the question and returns the question', async () => {
    const question = { id: 7, level: 'build' };
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(question), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    const result = await setQuestionLevel('HA-12', 7, 'build');

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/issues/HA-12/questions/7/level',
      expect.objectContaining({ method: 'PUT', body: '{"level":"build"}' }),
    );
    expect(result).toEqual(question);
  });
});

describe('chat page calls', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  const workspace = { id: 4, provider: 'slack', externalId: 'T1', name: 'Fellowship', hasToken: true, hasAppToken: false, appTokenUnreadable: false, createdAt: '2026-01-01T00:00:00Z', projectIds: [] };

  it('getChatWorkspaces GETs the list', async () => {
    const fetchMock = vi.fn(async () => new Response(JSON.stringify([workspace]), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await expect(getChatWorkspaces()).resolves.toEqual([workspace]);

    expect(fetchMock).toHaveBeenCalledWith('/api/chat/workspaces', expect.anything());
  });

  it('getChatDelivery GETs the delivery state', async () => {
    const delivery = {
      linksOn: false,
      workspaces: [{ workspaceId: 4, waiting: 2, dropped: 1, lastSaid: 'ratelimited', lastSaidAt: null, failingSince: null, listeningSince: null, listenFailingSince: null, listenLastSaid: null }],
    };
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(delivery), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await expect(getChatDelivery()).resolves.toEqual(delivery);

    expect(fetchMock).toHaveBeenCalledWith('/api/chat/delivery', expect.anything());
  });

  it('createChatWorkspace POSTs the token alone and returns the workspace', async () => {
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(workspace), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await expect(createChatWorkspace('xoxb-a.b.c')).resolves.toEqual(workspace);

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/chat/workspaces',
      expect.objectContaining({ method: 'POST', body: '{"token":"xoxb-a.b.c"}' }),
    );
  });

  it('replaceChatToken PUTs the token to the workspace', async () => {
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(workspace), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await expect(replaceChatToken(4, 'xoxb-d.e.f')).resolves.toEqual(workspace);

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/chat/workspaces/4/token',
      expect.objectContaining({ method: 'PUT', body: '{"token":"xoxb-d.e.f"}' }),
    );
  });

  it('setChatFilingColumn PUTs the column, or null to clear it, to the workspace filing-column route', async () => {
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(workspace), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await expect(setChatFilingColumn(4, 7)).resolves.toEqual(workspace);
    await expect(setChatFilingColumn(4, null)).resolves.toEqual(workspace);

    expect(fetchMock).toHaveBeenNthCalledWith(
      1,
      '/api/chat/workspaces/4/filing-column',
      expect.objectContaining({ method: 'PUT', body: '{"statusId":7}' }),
    );
    expect(fetchMock).toHaveBeenNthCalledWith(
      2,
      '/api/chat/workspaces/4/filing-column',
      expect.objectContaining({ method: 'PUT', body: '{"statusId":null}' }),
    );
  });

  it('setChatAppToken PUTs the token to the workspace app-token route', async () => {
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(workspace), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await expect(setChatAppToken(4, 'a-b-c')).resolves.toEqual(workspace);

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/chat/workspaces/4/app-token',
      expect.objectContaining({ method: 'PUT', body: '{"token":"a-b-c"}' }),
    );
  });

  it('removeChatAppToken DELETEs the app token and tolerates the empty answer', async () => {
    const fetchMock = vi.fn(async () => new Response(null, { status: 204 }));
    vi.stubGlobal('fetch', fetchMock);

    await expect(removeChatAppToken(4)).resolves.toBeUndefined();

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/chat/workspaces/4/app-token',
      expect.objectContaining({ method: 'DELETE' }),
    );
  });

  it('deleteChatWorkspace DELETEs the workspace and tolerates the empty answer', async () => {
    const fetchMock = vi.fn(async () => new Response(null, { status: 204 }));
    vi.stubGlobal('fetch', fetchMock);

    await expect(deleteChatWorkspace(4)).resolves.toBeUndefined();

    expect(fetchMock).toHaveBeenCalledWith('/api/chat/workspaces/4', expect.objectContaining({ method: 'DELETE' }));
  });

  it('getChatManifest GETs the manifest', async () => {
    const manifest = { provider: 'slack', manifest: '{"display_information":{}}' };
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(manifest), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await expect(getChatManifest()).resolves.toEqual(manifest);

    expect(fetchMock).toHaveBeenCalledWith('/api/chat/manifest', expect.anything());
  });
});

describe('my Slack links', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  const stub = (body: unknown, status = 200) => {
    const fetchMock = vi.fn(async () => new Response(body === null ? null : JSON.stringify(body), { status }));
    vi.stubGlobal('fetch', fetchMock);
    return fetchMock;
  };

  it('reads the list', async () => {
    const fetchMock = stub({ linksOn: true, workspaces: [] });
    await getMyChat();
    expect(fetchMock).toHaveBeenCalledWith('/api/me/chat', expect.anything());
  });

  it('reads the suggestion of one workspace', async () => {
    const fetchMock = stub({ member: null });
    await getChatSuggestion(4);
    expect(fetchMock).toHaveBeenCalledWith('/api/me/chat/workspaces/4/suggestion', expect.anything());
  });

  it('reads the members of one workspace', async () => {
    const fetchMock = stub([]);
    await getChatMembers(4);
    expect(fetchMock).toHaveBeenCalledWith('/api/me/chat/workspaces/4/members', expect.anything());
  });

  it('POSTs the workspace and member to link', async () => {
    const fetchMock = stub({ id: 1 });
    await linkChatMember(4, 'U1');
    expect(fetchMock).toHaveBeenCalledWith(
      '/api/me/chat/links',
      expect.objectContaining({ method: 'POST', body: '{"workspaceId":4,"memberId":"U1"}' }),
    );
  });

  it('POSTs the secret in the body, never in the address', async () => {
    const fetchMock = stub({ id: 1 });
    await confirmChatLink('s3cret');
    expect(fetchMock).toHaveBeenCalledWith(
      '/api/me/chat/links/confirm',
      expect.objectContaining({ method: 'POST', body: '{"secret":"s3cret"}' }),
    );
    const [address] = fetchMock.mock.calls[0] as unknown as [string];
    expect(address).not.toContain('s3cret');
  });

  it('DELETEs a link by id', async () => {
    const fetchMock = stub(null, 204);
    await unlinkChat(9);
    expect(fetchMock).toHaveBeenCalledWith('/api/me/chat/links/9', expect.objectContaining({ method: 'DELETE' }));
  });

  it('PUTs a switch by id', async () => {
    const fetchMock = stub({ id: 9 });
    await setChatLinkSwitches(9, { runnerFailures: false });
    expect(fetchMock).toHaveBeenCalledWith(
      '/api/me/chat/links/9',
      expect.objectContaining({ method: 'PUT', body: '{"runnerFailures":false}' }),
    );
  });

  it('PUTs the Stuck tickets switch alone, without the other field', async () => {
    const fetchMock = stub({ id: 9 });
    await setChatLinkSwitches(9, { stuckTickets: false });
    expect(fetchMock).toHaveBeenCalledWith(
      '/api/me/chat/links/9',
      expect.objectContaining({ method: 'PUT', body: '{"stuckTickets":false}' }),
    );
  });

  it('PUTs the Slack conversations runner by name, and an empty name to clear it', async () => {
    const fetchMock = stub({ id: 9 });
    await setChatLinkSwitches(9, { assistantRunner: 'Nimbus' });
    expect(fetchMock).toHaveBeenCalledWith(
      '/api/me/chat/links/9',
      expect.objectContaining({ method: 'PUT', body: '{"assistantRunner":"Nimbus"}' }),
    );
    await setChatLinkSwitches(9, { assistantRunner: '' });
    expect(fetchMock).toHaveBeenLastCalledWith(
      '/api/me/chat/links/9',
      expect.objectContaining({ method: 'PUT', body: '{"assistantRunner":""}' }),
    );
  });
});

describe("everybody's Slack links", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('reads every link', async () => {
    const fetchMock = vi.fn(async () => new Response('[]', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);
    await expect(getChatLinks()).resolves.toEqual([]);
    expect(fetchMock).toHaveBeenCalledWith('/api/chat/links', expect.anything());
  });

  it('DELETEs a link by id on the admin route', async () => {
    const fetchMock = vi.fn(async () => new Response(null, { status: 204 }));
    vi.stubGlobal('fetch', fetchMock);
    await deleteChatLink(9);
    expect(fetchMock).toHaveBeenCalledWith('/api/chat/links/9', expect.objectContaining({ method: 'DELETE' }));
  });
});

describe('known failures', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  const stub = () => {
    const fetchMock = vi.fn(async () => new Response('[]', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);
    return fetchMock;
  };

  it('reads the active ones by default and the retired filter when asked', async () => {
    const fetchMock = stub();

    await getKnownFailures(4);
    await getKnownFailures(4, 'all');

    expect(fetchMock).toHaveBeenNthCalledWith(1, '/api/projects/4/known-failures?retired=false', expect.anything());
    expect(fetchMock).toHaveBeenNthCalledWith(2, '/api/projects/4/known-failures?retired=all', expect.anything());
  });

  it('POSTs a record with its four fields', async () => {
    const fetchMock = stub();
    const input = { name: 'Suite.Slow', summary: 'Times out.', where: null, evidence: 'Run 12' };

    await recordKnownFailure(4, input);

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/projects/4/known-failures',
      expect.objectContaining({ method: 'POST', body: JSON.stringify(input) }),
    );
  });

  it('POSTs a retirement with its note, or with none', async () => {
    const fetchMock = stub();

    await retireKnownFailure(4, 9, 'Fixed upstream.');
    await retireKnownFailure(4, 9, null);

    expect(fetchMock).toHaveBeenNthCalledWith(
      1,
      '/api/projects/4/known-failures/9/retire',
      expect.objectContaining({ method: 'POST', body: '{"note":"Fixed upstream."}' }),
    );
    expect(fetchMock).toHaveBeenNthCalledWith(
      2,
      '/api/projects/4/known-failures/9/retire',
      expect.objectContaining({ method: 'POST', body: '{"note":null}' }),
    );
  });
});

describe('a read through a redeploy', () => {
  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  const answer = (status: number, body = '[]') => new Response(body, { status });

  it('retries a GET whose connection was refused, and returns what the second try read', async () => {
    vi.useFakeTimers();
    const fetchMock = vi
      .fn()
      .mockRejectedValueOnce(new TypeError('Failed to fetch'))
      .mockResolvedValueOnce(answer(200, '[{"id":1}]'));
    vi.stubGlobal('fetch', fetchMock);

    const read = getChatLinks();
    await vi.runAllTimersAsync();

    expect(await read).toEqual([{ id: 1 }]);
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it('retries a GET answered 503 once, then throws the second answer', async () => {
    vi.useFakeTimers();
    const fetchMock = vi.fn(async () => answer(503, 'Service Unavailable'));
    vi.stubGlobal('fetch', fetchMock);

    const read = getChatLinks();
    const settled = expect(read).rejects.toMatchObject({ status: 503 });
    await vi.runAllTimersAsync();
    await settled;

    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it('waits before the second try rather than asking at once', async () => {
    vi.useFakeTimers();
    const fetchMock = vi.fn().mockResolvedValueOnce(answer(502)).mockResolvedValueOnce(answer(200));
    vi.stubGlobal('fetch', fetchMock);

    const read = getChatLinks();
    await vi.advanceTimersByTimeAsync(100);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    await vi.runAllTimersAsync();
    await read;
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it('never retries a write', async () => {
    const fetchMock = vi.fn(async () => answer(503, 'Service Unavailable'));
    vi.stubGlobal('fetch', fetchMock);

    await expect(unlinkChat(3)).rejects.toMatchObject({ status: 503 });

    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  it('never retries a write whose connection was refused', async () => {
    const fetchMock = vi.fn().mockRejectedValue(new TypeError('Failed to fetch'));
    vi.stubGlobal('fetch', fetchMock);

    await expect(unlinkChat(3)).rejects.toBeInstanceOf(TypeError);

    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  it('does not retry a GET answered 500', async () => {
    const fetchMock = vi.fn(async () => answer(500, 'boom'));
    vi.stubGlobal('fetch', fetchMock);

    await expect(getChatLinks()).rejects.toMatchObject({ status: 500 });

    expect(fetchMock).toHaveBeenCalledTimes(1);
  });
});

describe('pitch calls', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('getPitches GETs the page with the params it was given', async () => {
    const page = { pitches: [], total: 0 };
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(page), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    const result = await getPitches(new URLSearchParams({ projectId: '3', state: 'waiting' }));

    expect(fetchMock).toHaveBeenCalledWith('/api/pitches?projectId=3&state=waiting', expect.anything());
    expect(result).toEqual(page);
  });

  it('getPitches passes an order and unjudged through', async () => {
    const page = { pitches: [], total: 0 };
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(page), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await getPitches(new URLSearchParams({ order: 'agents', unjudged: 'true' }));

    expect(fetchMock).toHaveBeenCalledWith('/api/pitches?order=agents&unjudged=true', expect.anything());
  });

  it('getPitchSources GETs the counts by source with the params it was given', async () => {
    const counts = { sources: [{ sourceKind: 'outside', source: 'sentinel', count: 4 }] };
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(counts), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    const result = await getPitchSources(new URLSearchParams({ projectId: '3', state: 'waiting' }));

    expect(fetchMock).toHaveBeenCalledWith('/api/pitches/sources?projectId=3&state=waiting', expect.anything());
    expect(result).toEqual(counts);
  });

  it('getPitch GETs the one pitch by id', async () => {
    const fetchMock = vi.fn(async () => new Response(JSON.stringify({ id: 9 }), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    const result = await getPitch(9);

    expect(fetchMock).toHaveBeenCalledWith('/api/pitches/9', expect.anything());
    expect(result).toEqual({ id: 9 });
  });

  it('addPitch POSTs the request and returns the pitch', async () => {
    const fetchMock = vi.fn(async () => new Response(JSON.stringify({ id: 4 }), { status: 201 }));
    vi.stubGlobal('fetch', fetchMock);

    const result = await addPitch({ projectId: 3, title: 'a title', body: 'a body', brainstormKey: 'HA-7' });

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/pitches',
      expect.objectContaining({
        method: 'POST',
        body: '{"projectId":3,"title":"a title","body":"a body","brainstormKey":"HA-7"}',
      }),
    );
    expect(result).toEqual({ id: 4 });
  });

  it('addPitchVerdict POSTs the call and reason and returns the pitch', async () => {
    const fetchMock = vi.fn(async () => new Response(JSON.stringify({ id: 4, state: 'turned_down' }), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    const result = await addPitchVerdict(4, { call: 'no', reason: 'not yet' });

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/pitches/4/verdicts',
      expect.objectContaining({ method: 'POST', body: '{"call":"no","reason":"not yet"}' }),
    );
    expect(result).toEqual({ id: 4, state: 'turned_down' });
  });
});

describe('getBoardCards', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('asks nothing for no keys', async () => {
    const fetchMock = vi.fn();
    vi.stubGlobal('fetch', fetchMock);

    expect(await getBoardCards([])).toEqual([]);
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it('sends the keys comma-joined', async () => {
    const fetchMock = vi.fn(async () => new Response('[{"key":"HA-1"}]', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    expect(await getBoardCards(['HA-1', 'HA-2'])).toEqual([{ key: 'HA-1' }]);
    expect(fetchMock).toHaveBeenCalledWith(`/api/board/cards?keys=HA-1,HA-2&${OFFSET}`, expect.anything());
  });

  it('reads past the server\'s hundred keys in more than one request', async () => {
    const fetchMock = vi.fn(async () => new Response('[]', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await getBoardCards(Array.from({ length: 230 }, (_, i) => `HA-${i + 1}`));

    expect(fetchMock).toHaveBeenCalledTimes(3);
  });
});

describe('the reads that answer humanWorkState', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it.each([
    ['the board', () => getBoard(), `/api/board?${OFFSET}`],
    ['one issue', () => getIssue('AER-1'), `/api/issues/AER-1?${OFFSET}`],
  ])('send the reader\'s offset on %s', async (_name, read, url) => {
    const fetchMock = vi.fn(async () => new Response('{}', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await read();

    expect(fetchMock).toHaveBeenCalledWith(url, expect.anything());
  });
});

describe('getBoardTrimmed', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('limits the Done and the limited columns, naming no full column by default', async () => {
    const fetchMock = vi.fn(async () => new Response('{}', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await getBoardTrimmed();

    expect(fetchMock).toHaveBeenCalledWith(`/api/board?terminalCards=30&columnCards=30&${OFFSET}`, expect.anything());
  });

  it('names the columns pressed whole', async () => {
    const fetchMock = vi.fn(async () => new Response('{}', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await getBoardTrimmed([7, 8]);

    expect(fetchMock).toHaveBeenCalledWith(
      `/api/board?terminalCards=30&columnCards=30&fullColumns=7,8&${OFFSET}`,
      expect.anything(),
    );
  });
});
