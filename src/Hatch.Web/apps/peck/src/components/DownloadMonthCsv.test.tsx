import { renderToStaticMarkup } from 'react-dom/server';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { FileResult } from '../keep/api';
import type { TimeSession } from '../keep/timeMonth';
import { buttonLabelled, findAll, flush, textOf } from './testHelpers';

/* One slot of state and one ref, so the component can be called and read without a DOM, as RoundingControl.test.tsx does. */
let slot: unknown = undefined;
let ref: { current: unknown } = { current: false };
vi.mock('react', async (original) => ({
  ...(await original<typeof import('react')>()),
  useState: (initial: unknown) => [slot === undefined ? initial : slot, (next: unknown) => (slot = next)],
  useRef: () => ref,
}));

let online = true;
vi.mock('../lib/useSignal', () => ({ useSignal: () => online }));

const downloadMonthCsv = vi.fn<(month: string, offsetMinutes: number) => Promise<FileResult>>();
vi.mock('../keep', () => ({ keep: { downloadMonthCsv: (month: string, offsetMinutes: number) => downloadMonthCsv(month, offsetMinutes) } }));

const saveFile = vi.fn();
vi.mock('../lib/reportPdf', async (original) => ({ ...(await original<typeof import('../lib/reportPdf')>()), saveFile: (...args: unknown[]) => saveFile(...args) }));

const { DownloadMonthCsv } = await import('./DownloadMonthCsv');

const session = (id: string, ended: boolean): TimeSession => ({
  id,
  startedAt: Date.parse('2026-11-03T09:10:00Z'),
  endedAt: ended ? Date.parse('2026-11-03T10:10:00Z') : null,
  purpose: null,
  notes: [],
  tickets: [],
  lines: [],
  seconds: ended ? 3600 : null,
  hours: ended ? 1 : null,
  focus: null,
});
const ended = (count: number) => Array.from({ length: count }, (_, i) => session(`s${i}`, true));
const element = (sessions: TimeSession[]) => DownloadMonthCsv({ month: '2026-11', offsetMinutes: 60, sessions });
const text = (sessions: TimeSession[]) => textOf(element(sessions));
const press = (sessions: TimeSession[]) => void buttonLabelled(element(sessions), 'Download CSV')!.props.onClick();

beforeEach(() => {
  slot = undefined;
  ref = { current: false };
  online = true;
  downloadMonthCsv.mockReset().mockResolvedValue({ kind: 'ok', blob: new Blob(['x']), fileName: null });
  saveFile.mockReset();
});

describe('<DownloadMonthCsv>', () => {
  it('counts the ended sessions in the plural', () => {
    expect(text(ended(3))).toContain('3 sessions in the file');
    expect(text(ended(0).concat([session('r', false)]))).toContain('0 sessions in the file');
  });

  it('counts one in the singular', () => {
    expect(text(ended(1))).toContain('1 session in the file');
    expect(text(ended(1))).not.toContain('1 sessions');
  });

  it('says a running session is left out, and counts only the ended ones', () => {
    const sessions = [...ended(2), session('run', false)];

    expect(text(sessions)).toContain('2 sessions in the file');
    expect(text(sessions)).toContain('Your running session is left out until you clock out.');
    expect(text(ended(2))).not.toContain('running session');
  });

  it('is disabled where no session has ended', () => {
    const html = renderToStaticMarkup(element([session('run', false)]));

    expect(html).toMatch(/<button[^>]*disabled=""[^>]*>Download CSV/);
  });

  it('draws nothing for a month with no session', () => {
    expect(element([])).toBeNull();
  });

  it('asks for the page’s own month and offset, and saves what comes', async () => {
    press(ended(2));
    expect(downloadMonthCsv).toHaveBeenCalledWith('2026-11', 60);
    await flush();

    expect(saveFile).toHaveBeenCalledTimes(1);
    expect(renderToStaticMarkup(element(ended(2)))).not.toContain('role="alert"');
    expect(text(ended(2))).toContain('Download CSV');
  });

  it('says Preparing…, disabled, and a second press does nothing, while the file is on its way', async () => {
    downloadMonthCsv.mockReturnValue(new Promise(() => {}));

    press(ended(2));
    await flush();

    const html = renderToStaticMarkup(element(ended(2)));
    expect(html).toMatch(/<button[^>]*disabled=""[^>]*>Preparing…/);

    // The button is disabled in a browser; the ref is what holds where a second press still lands.
    findAll(element(ended(2)), 'button')[0].props.onClick();
    await flush();
    expect(downloadMonthCsv).toHaveBeenCalledTimes(1);
  });

  it('shows a refusal’s sentence in an alert, and the label is back', async () => {
    downloadMonthCsv.mockResolvedValue({ kind: 'refused', sentence: 'month must be YYYY-MM' });

    press(ended(2));
    await flush();

    const html = renderToStaticMarkup(element(ended(2)));
    expect(html).toMatch(/role="alert"[^>]*>month must be YYYY-MM/);
    expect(html).toContain('Download CSV');
    expect(saveFile).not.toHaveBeenCalled();
  });

  it('lets a second press through once the first has ended', async () => {
    press(ended(2));
    await flush();
    press(ended(2));
    await flush();

    expect(downloadMonthCsv).toHaveBeenCalledTimes(2);
  });

  it('is disabled, with a sentence of its own, where there is no signal', () => {
    online = false;

    const html = renderToStaticMarkup(element(ended(2)));

    expect(html).toMatch(/<button[^>]*disabled=""[^>]*>Download CSV/);
    expect(html).toMatch(/role="alert"[^>]*>Download CSV needs signal\./);
  });
});
