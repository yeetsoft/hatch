import { afterEach, describe, expect, it, vi } from 'vitest';
import { HttpError } from './errors';
import {
  dispositionName,
  downloadReportPdf,
  isPlainPress,
  pdfRefusal,
  PDF_UNREACHED,
  pressReportPdf,
  reportPdfHref,
  type PdfPress,
} from './reportPdf';

const base = { ids: [3, 5], from: '2026-11-17T00:00:00.000Z', to: '2026-11-30T12:00:00.000Z', offsetMinutes: -300, reader: 'client' as const };

describe('reportPdfHref', () => {
  it('repeats projectId for each project and carries the period, the offset and the words', () => {
    expect(reportPdfHref(base)).toBe(
      '/api/ambitions/report.pdf?projectId=3&projectId=5&from=2026-11-17T00%3A00%3A00.000Z&to=2026-11-30T12%3A00%3A00.000Z&offsetMinutes=-300&written=client',
    );
  });

  it('names no project where the tab is not narrowed', () => {
    expect(reportPdfHref({ ...base, ids: undefined })).not.toContain('projectId');
  });

  it('names from=start and no to for each ambition since it started', () => {
    const href = reportPdfHref({ ...base, from: 'start', to: null });
    expect(href).toContain('from=start');
    expect(href).not.toContain('to=');
  });

  it('says team where the switch does', () => {
    expect(reportPdfHref({ ...base, reader: 'team' })).toMatch(/written=team$/);
  });

  it('changes with each thing it is made from', () => {
    const was = reportPdfHref(base);
    expect(reportPdfHref({ ...base, ids: [3] })).not.toBe(was);
    expect(reportPdfHref({ ...base, from: 'start' })).not.toBe(was);
    expect(reportPdfHref({ ...base, to: null })).not.toBe(was);
    expect(reportPdfHref({ ...base, offsetMinutes: 0 })).not.toBe(was);
    expect(reportPdfHref({ ...base, reader: 'team' })).not.toBe(was);
  });
});

describe('dispositionName', () => {
  it('prefers the encoded name', () => {
    expect(
      dispositionName(`attachment; filename="Alpha progress 2026-11-30.pdf"; filename*=UTF-8''Caf%C3%A9%20progress%202026-11-30.pdf`),
    ).toBe('Café progress 2026-11-30.pdf');
  });

  it('reads the quoted name', () => {
    expect(dispositionName('attachment; filename="Alpha progress 2026-11-30.pdf"')).toBe('Alpha progress 2026-11-30.pdf');
  });

  it('reads a bare name', () => {
    expect(dispositionName('attachment; filename=report.pdf')).toBe('report.pdf');
  });

  it.each([null, '', 'attachment'])('falls back to progress.pdf for %j', (header) => {
    expect(dispositionName(header)).toBe('progress.pdf');
  });
});

describe('pdfRefusal', () => {
  it('reads a plain body as it is', () => {
    expect(pdfRefusal('The report could not be printed because no browser is installed for it.', 'fallback')).toBe(
      'The report could not be printed because no browser is installed for it.',
    );
  });

  it('unwraps a JSON string and an error', () => {
    expect(pdfRefusal('"written is client or team"', 'fallback')).toBe('written is client or team');
    expect(pdfRefusal('{"error":"nope"}', 'fallback')).toBe('nope');
  });

  it.each(['', '   ', '<html>x</html>', 'x'.repeat(301)])('falls back for %j', (text) => {
    expect(pdfRefusal(text, 'fallback')).toBe('fallback');
  });
});

describe('isPlainPress', () => {
  const press = { button: 0, metaKey: false, ctrlKey: false, shiftKey: false, altKey: false };

  it('is a left click alone', () => {
    expect(isPlainPress(press)).toBe(true);
    expect(isPlainPress({ ...press, button: 1 })).toBe(false);
    expect(isPlainPress({ ...press, ctrlKey: true })).toBe(false);
    expect(isPlainPress({ ...press, metaKey: true })).toBe(false);
    expect(isPlainPress({ ...press, shiftKey: true })).toBe(false);
  });
});

describe('downloadReportPdf', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
    vi.useRealTimers();
  });

  it('throws the server sentence, with the status, for a refusal', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => new Response('No browser here.', { status: 503, statusText: 'Service Unavailable' })));

    const error = await downloadReportPdf('/api/ambitions/report.pdf').catch((e: unknown) => e);

    expect(error).toBeInstanceOf(HttpError);
    expect((error as HttpError).message).toBe('No browser here.');
    expect((error as HttpError).status).toBe(503);
  });

  it('says the status where the refusal has no sentence', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => new Response('', { status: 503, statusText: 'Service Unavailable' })));

    await expect(downloadReportPdf('/x')).rejects.toThrow('503');
  });

  it('saves the file under the name the server gave, and lets the address go later', async () => {
    vi.useFakeTimers();
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => new Response('%PDF-1', { status: 200, headers: { 'Content-Disposition': 'attachment; filename="Alpha progress 2026-11-30.pdf"' } })),
    );
    const revoke = vi.fn();
    vi.stubGlobal('URL', { createObjectURL: () => 'blob:x', revokeObjectURL: revoke });
    const link = { href: '', download: '', style: { display: '' }, click: vi.fn(), remove: vi.fn() };
    const appended: unknown[] = [];
    vi.stubGlobal('document', { createElement: () => link, body: { appendChild: (node: unknown) => appended.push(node) } });

    await downloadReportPdf('/x');

    expect(link).toMatchObject({ href: 'blob:x', download: 'Alpha progress 2026-11-30.pdf' });
    expect(link.click).toHaveBeenCalledOnce();
    expect(link.remove).toHaveBeenCalledOnce();
    expect(appended).toEqual([link]);
    expect(revoke).not.toHaveBeenCalled();
    vi.runAllTimers();
    expect(revoke).toHaveBeenCalledWith('blob:x');
  });
});

describe('pressReportPdf', () => {
  const run = async (download: () => Promise<void>) => {
    const seen: PdfPress[] = [];
    await pressReportPdf('/x', (press) => seen.push(press), download);
    return seen;
  };

  it('reads Preparing, then idle, for a file that came', async () => {
    expect(await run(async () => {})).toEqual([
      { preparing: true, refusal: null },
      { preparing: false, refusal: null },
    ]);
  });

  it('returns with the server sentence for a refusal', async () => {
    const seen = await run(async () => {
      throw new HttpError('No browser here.', 503);
    });

    expect(seen).toEqual([
      { preparing: true, refusal: null },
      { preparing: false, refusal: 'No browser here.' },
    ]);
  });

  it('says it could not be downloaded where the server never answered', async () => {
    const seen = await run(async () => {
      throw new TypeError('Failed to fetch');
    });

    expect(seen.at(-1)).toEqual({ preparing: false, refusal: PDF_UNREACHED });
  });
});
