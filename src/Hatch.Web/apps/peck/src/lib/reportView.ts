/** The two ways the "In and out" card can be read. Chart is where it starts. */
export type ReportView = 'chart' | 'table';

/** Where the choice is kept: this device's own storage, under Peck's own name. One choice for every report, never sent anywhere. */
export const VIEW_KEY = 'peck.report.view';

export function isView(value: unknown): value is ReportView {
  return value === 'chart' || value === 'table';
}

/** The view the person chose, or the chart. A store that throws (storage turned off, or not there) or holds anything else reads as the chart, and says nothing. */
export function readView(): ReportView {
  try {
    const stored = globalThis.localStorage?.getItem(VIEW_KEY);
    return isView(stored) ? stored : 'chart';
  } catch {
    return 'chart';
  }
}

/** Keeps the choice. A store that cannot be written is not worth an error: the view holds until the page is reloaded. */
export function writeView(view: ReportView): void {
  try {
    globalThis.localStorage?.setItem(VIEW_KEY, view);
  } catch {
    // Not kept: the card opens on the chart next time, which is where it began.
  }
}
