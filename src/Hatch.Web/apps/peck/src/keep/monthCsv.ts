import type { Api, FileResult } from './api';

/**
 * One month of the person's ended work sessions as a CSV file. Needs signal, is never queued, and
 * nothing of it is kept: Download CSV fetches it fresh every press. `month` is `2026-11`, and the
 * offset is the one the page's list was read with, so the file and the count on screen agree.
 */
export function createDownloadMonthCsv({ api, isOnline }: { api: Api; isOnline: () => boolean }) {
  return async function downloadMonthCsv(month: string, offsetMinutes: number): Promise<FileResult> {
    if (!isOnline()) return { kind: 'no-signal' };

    const asked = new URLSearchParams({ month, offsetMinutes: String(offsetMinutes) });

    return api.file(`/api/me/work-sessions/month.csv?${asked}`);
  };
}
