import { describe, expect, it, vi } from 'vitest';
import { createApi } from './api';
import { createDownloadMonthCsv } from './monthCsv';
import { aSignInPage, hatchSays } from './testKit';

function setup(answer: () => Response | Promise<Response>, online = true) {
  const fetch = vi.fn(async (_input: RequestInfo | URL) => answer());
  return { download: createDownloadMonthCsv({ api: createApi(fetch), isOnline: () => online }), fetch };
}

describe('downloadMonthCsv', () => {
  it('asks for the month with its offset, and hands back the file with the name the server gave', async () => {
    const { download, fetch } = setup(
      () => new Response('Date,Time,Hours,Purpose\r\n', { status: 200, headers: { 'Hatch-Revision': '1', 'Content-Disposition': 'attachment; filename="work-sessions-2026-11.csv"' } }),
    );

    const result = await download('2026-11', 60);

    expect(String(fetch.mock.calls[0][0])).toBe('/api/me/work-sessions/month.csv?month=2026-11&offsetMinutes=60');
    expect(result.kind).toBe('ok');
    if (result.kind === 'ok') expect(result.fileName).toBe('attachment; filename="work-sessions-2026-11.csv"');
  });

  it('keeps a negative offset', async () => {
    const { download, fetch } = setup(() => new Response('x', { status: 200, headers: { 'Hatch-Revision': '1' } }));

    await download('2026-11', -300);

    expect(String(fetch.mock.calls[0][0])).toBe('/api/me/work-sessions/month.csv?month=2026-11&offsetMinutes=-300');
  });

  it('is no-signal, and fetches nothing, where the browser says offline', async () => {
    const { download, fetch } = setup(() => new Response('x', { status: 200 }), false);

    expect(await download('2026-11', 60)).toEqual({ kind: 'no-signal' });
    expect(fetch).not.toHaveBeenCalled();
  });

  it('carries a 400’s sentence', async () => {
    const { download } = setup(() => hatchSays(400, 'month must be YYYY-MM'));

    expect(await download('2026-1', 60)).toEqual({ kind: 'refused', sentence: 'month must be YYYY-MM' });
  });

  it('is unauthorized for a 401', async () => {
    const { download } = setup(() => hatchSays(401, 'sign in'));

    expect(await download('2026-11', 60)).toEqual({ kind: 'unauthorized' });
  });

  it('reads an answer without Hatch-Revision as no-signal', async () => {
    const { download } = setup(() => aSignInPage());

    expect(await download('2026-11', 60)).toEqual({ kind: 'no-signal' });
  });
});
