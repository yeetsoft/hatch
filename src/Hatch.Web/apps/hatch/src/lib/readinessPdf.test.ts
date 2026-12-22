import { describe, expect, it } from 'vitest';
import { READINESS_PDF_ROUTE, readinessPdfHref } from './readinessPdf';

describe('the readiness file address', () => {
  it('carries the project, since, offset and reader, and one leaveOut for each id', () => {
    const href = readinessPdfHref({
      projectId: 7,
      since: '2026-12-07T12:00:00Z',
      offsetMinutes: -330,
      written: 'team',
      leaveOut: [11, 20],
    });
    const url = new URL(href, 'http://hatch.test');

    expect(url.pathname).toBe(READINESS_PDF_ROUTE);
    expect(url.searchParams.get('projectId')).toBe('7');
    expect(url.searchParams.get('since')).toBe('2026-12-07T12:00:00Z');
    expect(url.searchParams.get('offsetMinutes')).toBe('-330');
    expect(url.searchParams.get('written')).toBe('team');
    expect(url.searchParams.getAll('leaveOut')).toEqual(['11', '20']);
  });

  it('carries no leaveOut where nothing is unticked, and writes the colons of since safely', () => {
    const href = readinessPdfHref({ projectId: 7, since: '2026-12-07T12:00:00+02:00', offsetMinutes: 0, written: 'client', leaveOut: [] });

    expect(href).not.toContain('leaveOut');
    expect(href).toContain('since=2026-12-07T12%3A00%3A00%2B02%3A00');
  });
});
