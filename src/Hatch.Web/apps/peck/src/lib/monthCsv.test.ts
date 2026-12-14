import { describe, expect, it } from 'vitest';
import type { FileResult } from '../keep/api';
import { CSV_IDLE, CSV_UNREACHED, FALLBACK_CSV_NAME, pressMonthCsv, type CsvPress } from './monthCsv';
import { dispositionName } from './reportPdf';

describe('the CSV’s fallback name', () => {
  it('is work-sessions.csv where the header names nothing', () => {
    expect(FALLBACK_CSV_NAME).toBe('work-sessions.csv');
    expect(dispositionName(null, FALLBACK_CSV_NAME)).toBe('work-sessions.csv');
    expect(dispositionName('attachment', FALLBACK_CSV_NAME)).toBe('work-sessions.csv');
    expect(dispositionName('attachment; filename="work-sessions-2026-11.csv"', FALLBACK_CSV_NAME)).toBe('work-sessions-2026-11.csv');
  });
});

describe('pressMonthCsv', () => {
  const run = async (result: FileResult, save: (blob: Blob, fileName: string | null) => void = () => {}) => {
    const seen: CsvPress[] = [];
    await pressMonthCsv(() => Promise.resolve(result), (press) => seen.push(press), save);
    return seen;
  };

  it('reads Preparing, then idle, and saves the file that came', async () => {
    const saved: [Blob, string | null][] = [];
    const blob = new Blob(['Date,Time,Hours,Purpose'], { type: 'text/csv' });

    const seen = await run({ kind: 'ok', blob, fileName: 'attachment; filename="work-sessions-2026-11.csv"' }, (b, name) => saved.push([b, name]));

    expect(seen).toEqual([{ preparing: true, refusal: null }, CSV_IDLE]);
    expect(saved).toEqual([[blob, 'attachment; filename="work-sessions-2026-11.csv"']]);
  });

  it('says it needs signal for no-signal', async () => {
    expect(await run({ kind: 'no-signal' })).toEqual([
      { preparing: true, refusal: null },
      { preparing: false, refusal: 'Download CSV needs signal.' },
    ]);
  });

  it('reads the server sentence for a refusal', async () => {
    expect((await run({ kind: 'refused', sentence: 'month must be YYYY-MM' })).at(-1)).toEqual({ preparing: false, refusal: 'month must be YYYY-MM' });
  });

  it('says the file could not be downloaded for anything else, or a refusal with no sentence', async () => {
    expect(CSV_UNREACHED).toBe('The file could not be downloaded.');
    expect((await run({ kind: 'failed' })).at(-1)).toEqual({ preparing: false, refusal: CSV_UNREACHED });
    expect((await run({ kind: 'unauthorized' })).at(-1)).toEqual({ preparing: false, refusal: CSV_UNREACHED });
    expect((await run({ kind: 'refused', sentence: '' })).at(-1)).toEqual({ preparing: false, refusal: CSV_UNREACHED });
  });

  it('lets a download that throws end as a failure, not as Preparing for good', async () => {
    const seen: CsvPress[] = [];
    await pressMonthCsv(() => Promise.reject(new Error('boom')), (press) => seen.push(press));

    expect(seen.at(-1)).toEqual({ preparing: false, refusal: CSV_UNREACHED });
  });
});
