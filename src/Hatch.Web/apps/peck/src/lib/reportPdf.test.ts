import { describe, expect, it } from 'vitest';
import type { FileResult } from '../keep/api';
import { dispositionName, PDF_IDLE, PDF_UNREACHED, pdfRefusal, pressReportPdf, type PdfPress } from './reportPdf';

describe('dispositionName', () => {
  it('reads the UTF-8 name first', () => {
    expect(dispositionName(`attachment; filename="report.pdf"; filename*=UTF-8''Caf%C3%A9.pdf`)).toBe('Café.pdf');
  });

  it('falls back to the plain quoted name', () => {
    expect(dispositionName('attachment; filename="L report 2026-12-04.pdf"')).toBe('L report 2026-12-04.pdf');
  });

  it('falls back to report.pdf where the header names nothing', () => {
    expect(dispositionName(null)).toBe('report.pdf');
    expect(dispositionName('attachment')).toBe('report.pdf');
  });
});

describe('pdfRefusal', () => {
  it('is the plain-text body', () => {
    expect(pdfRefusal('the report could not be printed', 'fallback')).toBe('the report could not be printed');
  });

  it('is the fallback for an empty, long or HTML body', () => {
    expect(pdfRefusal('', 'fallback')).toBe('fallback');
    expect(pdfRefusal('x'.repeat(301), 'fallback')).toBe('fallback');
    expect(pdfRefusal('<html>Not found</html>', 'fallback')).toBe('fallback');
  });

  it('unwraps a JSON string', () => {
    expect(pdfRefusal('"not found"', 'fallback')).toBe('not found');
  });

  it('unwraps an { error } body', () => {
    expect(pdfRefusal('{"error":"a report covers at most 366 days"}', 'fallback')).toBe('a report covers at most 366 days');
  });
});

describe('pressReportPdf', () => {
  const run = async (result: FileResult, save: (blob: Blob, fileName: string | null) => void = () => {}) => {
    const seen: PdfPress[] = [];
    await pressReportPdf(() => Promise.resolve(result), (press) => seen.push(press), save);
    return seen;
  };

  it('reads Preparing, then idle, and saves the file that came', async () => {
    const saved: [Blob, string | null][] = [];
    const blob = new Blob(['%PDF-1'], { type: 'application/pdf' });

    const seen = await run({ kind: 'ok', blob, fileName: 'attachment; filename="L report 2026-12-04.pdf"' }, (b, name) => saved.push([b, name]));

    expect(seen).toEqual([{ preparing: true, refusal: null }, PDF_IDLE]);
    expect(saved).toEqual([[blob, 'attachment; filename="L report 2026-12-04.pdf"']]);
  });

  it('says it needs signal for no-signal', async () => {
    expect(await run({ kind: 'no-signal' })).toEqual([
      { preparing: true, refusal: null },
      { preparing: false, refusal: 'Download PDF needs signal.' },
    ]);
  });

  it('reads the server sentence for a refusal', async () => {
    expect(await run({ kind: 'refused', sentence: 'a report covers at most 366 days' })).toEqual([
      { preparing: true, refusal: null },
      { preparing: false, refusal: 'a report covers at most 366 days' },
    ]);
  });

  it('says it could not be downloaded for anything else', async () => {
    expect((await run({ kind: 'failed' })).at(-1)).toEqual({ preparing: false, refusal: PDF_UNREACHED });
    expect((await run({ kind: 'unauthorized' })).at(-1)).toEqual({ preparing: false, refusal: PDF_UNREACHED });
  });
});
