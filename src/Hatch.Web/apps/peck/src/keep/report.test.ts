import { describe, expect, it, vi } from 'vitest';
import { emptyReport } from '../lib/reportSamples';
import { createApi } from './api';
import { createReadReport } from './report';
import { aSignInPage, hatchSays } from './testKit';

const query = { from: '2026-11-29T23:00:00.000Z', to: '2026-12-06T23:00:00.000Z', offsetMinutes: 60 };

function setup(answer: () => Response | Promise<Response>, online = true) {
  const fetch = vi.fn(async (_input: RequestInfo | URL) => answer());
  return { read: createReadReport({ api: createApi(fetch), isOnline: () => online }), fetch };
}

describe('readReport', () => {
  it('asks for the list’s report with the two instants and the offset', async () => {
    const { read, fetch } = setup(() => hatchSays(200, emptyReport()));

    expect(await read('PECK', query)).toEqual({ kind: 'ok', report: emptyReport() });
    expect(String(fetch.mock.calls[0][0])).toBe('/api/lists/PECK/report?from=2026-11-29T23%3A00%3A00.000Z&to=2026-12-06T23%3A00%3A00.000Z&offsetMinutes=60');
  });

  it('asks for the client’s read with written=client, and for the person’s with nothing', async () => {
    const { read, fetch } = setup(() => hatchSays(200, emptyReport()));

    await read('PECK', query, 'client');
    await read('PECK', query, 'person');

    expect(String(fetch.mock.calls[0][0])).toContain('&written=client');
    expect(String(fetch.mock.calls[1][0])).not.toContain('written');
  });

  it('takes an answer without what went out or what was left out for none', async () => {
    const { wentOut: _went, ...noWentOut } = emptyReport();
    const { leftOut: _left, ...noLeftOut } = emptyReport();
    expect(await setup(() => hatchSays(200, noWentOut)).read('PECK', query)).toEqual({ kind: 'failed' });
    expect(await setup(() => hatchSays(200, noLeftOut)).read('PECK', query)).toEqual({ kind: 'failed' });
  });

  it('is no signal offline, with nothing fetched', async () => {
    const { read, fetch } = setup(() => hatchSays(200, emptyReport()), false);

    expect(await read('PECK', query)).toEqual({ kind: 'no-signal' });
    expect(fetch).not.toHaveBeenCalled();
  });

  it('is no signal behind a Wi-Fi sign-in page, or with Hatch out of reach', async () => {
    expect(await setup(aSignInPage).read('PECK', query)).toEqual({ kind: 'no-signal' });
    expect(await setup(() => Promise.reject(new TypeError('Failed to fetch'))).read('PECK', query)).toEqual({ kind: 'no-signal' });
  });

  it('tells a list that is not the reader’s from a sign-in that ran out and from Hatch failing', async () => {
    expect(await setup(() => hatchSays(404)).read('NONE', query)).toEqual({ kind: 'missing' });
    expect(await setup(() => hatchSays(401)).read('PECK', query)).toEqual({ kind: 'signed-out' });
    expect(await setup(() => hatchSays(500)).read('PECK', query)).toEqual({ kind: 'failed' });
    expect(await setup(() => hatchSays(400, 'no')).read('PECK', query)).toEqual({ kind: 'failed' });
    expect(await setup(() => hatchSays(200, { totals: {} })).read('PECK', query)).toEqual({ kind: 'failed' });
  });
});
