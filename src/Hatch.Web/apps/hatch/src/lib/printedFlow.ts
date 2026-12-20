import type { CumulativeFlow, Status } from '../types';

/** One chart on the printed sheet: its heading in plain words, and the answer it draws. */
export interface PrintedFlowChart {
  title: string;
  answer: CumulativeFlow;
}

/**
 * What the flow charts' print view draws, put on the window by whatever renders
 * the page before the page's script runs. The page reads nothing itself.
 */
export interface PrintedFlow {
  /** Newest window first. */
  charts: PrintedFlowChart[];
  /** The board's columns, as `GET /api/statuses` returns them. */
  statuses: Status[];
  /** The offset of the zone the charts are drawn in, in minutes, east positive. */
  offsetMinutes: number;
  /** The instant the charts were written at, ISO 8601: the chart's `now`. */
  written: string;
}

declare global {
  interface Window {
    __hatchFlow?: PrintedFlow;
  }
}

/** The flow put on the window for this page, or null where there is none. */
export function readInjectedFlow(): PrintedFlow | null {
  if (typeof window === 'undefined') return null;

  const injected: unknown = window.__hatchFlow;
  if (typeof injected !== 'object' || injected === null) return null;

  const { charts } = injected as Partial<PrintedFlow>;

  return Array.isArray(charts) ? (injected as PrintedFlow) : null;
}
