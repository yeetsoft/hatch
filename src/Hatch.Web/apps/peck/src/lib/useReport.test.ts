import { describe, expect, it } from 'vitest';
import { emptyReport, sampleReport } from './reportSamples';
import { settle, type ReportState } from './useReport';

const loading: ReportState = { kind: 'loading' };
const drawn: ReportState = { kind: 'ready', report: sampleReport(), before: emptyReport() };
const ok = { kind: 'ok' as const, report: sampleReport() };

describe('settle', () => {
  it('draws what was read, with the period before where that was read too', () => {
    expect(settle(loading, ok, { kind: 'ok', report: emptyReport() })).toEqual(drawn);
  });

  it('drops only the comparison where the period before failed', () => {
    expect(settle(loading, ok, { kind: 'failed' })).toEqual({ kind: 'ready', report: sampleReport(), before: null });
    expect(settle(drawn, ok, { kind: 'no-signal' })).toEqual(drawn);
  });

  it('keeps a drawn report through a read that brings none back', () => {
    for (const kind of ['no-signal', 'failed', 'signed-out'] as const) {
      expect(settle(drawn, { kind }, null)).toBe(drawn);
      expect(settle(loading, { kind }, null)).toEqual({ kind });
    }
  });

  it('drops it where the list is no longer the reader’s', () => {
    expect(settle(drawn, { kind: 'missing' }, null)).toEqual({ kind: 'missing' });
  });
});
