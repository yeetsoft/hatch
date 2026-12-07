import type { Reader, ReportQuery } from '../lib/reportPeriod';
import type { Api, FileResult } from './api';

type Asked = { name: string; personId: string | null } | null;

/** What `GET /api/lists/{key}/report` answers (`ListReportDto`), as far as Peck reads it. */
export type ListReport = {
  from: string;
  to: string;
  /** Hatch's clock when it read; nothing after it is counted. */
  readAt: string;
  totals: { cameIn: number; done: number; dropped: number; openAtStart: number; openAtEnd: number; medianSecondsToDone: number | null };
  days: { day: string; cameIn: number; done: number; dropped: number }[];
  askedBy: { name: string | null; personId: string | null; cameIn: number; done: number; dropped: number }[];
  sources: { meeting: number; slack: number; email: number; other: number; none: number };
  /** Every todo that went out, oldest exit first. */
  wentOut: { key: string; title: string; askedBy: Asked; state: 'done' | 'dropped'; at: string }[];
  oldestOpen: { key: string; title: string; askedBy: Asked; madeAt: string; timesAsked: number }[];
  time: {
    countedSeconds: number;
    people: { personId: string; name: string | null; countedSeconds: number }[];
    todos: { key: string; title: string; askedBy: Asked; countedSeconds: number }[];
  };
  /** A ticket the reader may not see has an empty key and title, here and in `shipped`. */
  sent: { key: string; title: string; landed: boolean }[];
  shipped: { key: string; title: string }[];
  shelved: number;
  cameBack: number;
  /** Todos asked for again in the period, each once. */
  askedAgain: number;
  repeatAsks: number;
  /** What the todos marked left out of the report did in the period; the client's read holds none of them anywhere else. */
  leftOut: { todos: number; countedSeconds: number };
};

export type ReportResult =
  | { kind: 'ok'; report: ListReport }
  /** The browser says offline, or Hatch could not be reached. */
  | { kind: 'no-signal' }
  /** No list by that key, or not one the person is in. */
  | { kind: 'missing' }
  | { kind: 'signed-out' }
  /** Hatch answered and it was not an answer to read. */
  | { kind: 'failed' };

function isReport(body: Partial<ListReport> | null): body is ListReport {
  if (typeof body !== 'object' || body === null) return false;
  const lists = [body.days, body.askedBy, body.oldestOpen, body.time?.people, body.time?.todos, body.sent, body.shipped, body.wentOut];
  return typeof body.totals === 'object' && body.totals !== null && typeof body.sources === 'object' && body.sources !== null && typeof body.leftOut === 'object' && body.leftOut !== null && lists.every(Array.isArray);
}

/**
 * Reads one list's report from Hatch. The phone's copy does not reach far enough
 * back to add one up, so it needs signal, and nothing of it is kept.
 */
export function createReadReport({ api, isOnline }: { api: Api; isOnline: () => boolean }) {
  return async function readReport(list: string, query: ReportQuery, written: Reader = 'person'): Promise<ReportResult> {
    if (!isOnline()) return { kind: 'no-signal' };

    const asked = new URLSearchParams({ from: query.from, to: query.to, offsetMinutes: String(query.offsetMinutes) });
    if (written === 'client') asked.set('written', 'client');
    const read = await api.call<ListReport>(`/api/lists/${encodeURIComponent(list)}/report?${asked}`);
    if (read.kind === 'missing') return { kind: 'missing' };
    if (read.kind === 'failed') return { kind: read.reason === 'hatch-failing' ? 'failed' : read.reason };
    return read.kind === 'ok' && isReport(read.body) ? { kind: 'ok', report: read.body } : { kind: 'failed' };
  };
}

/**
 * The client's version of one list's report as a PDF. Needs signal, is never queued, and nothing
 * of it is kept: Download PDF fetches it fresh every press.
 */
export function createDownloadReportPdf({ api, isOnline }: { api: Api; isOnline: () => boolean }) {
  return async function downloadReportPdf(
    list: string, query: ReportQuery, periodKind: 'week' | 'month' | 'range', includeHours: boolean,
  ): Promise<FileResult> {
    if (!isOnline()) return { kind: 'no-signal' };

    const asked = new URLSearchParams({ from: query.from, to: query.to, offsetMinutes: String(query.offsetMinutes), period: periodKind });
    if (includeHours) asked.set('includeHours', 'true');

    return api.file(`/api/lists/${encodeURIComponent(list)}/report.pdf?${asked}`);
  };
}
