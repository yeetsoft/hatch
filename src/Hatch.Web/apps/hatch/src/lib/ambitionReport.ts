/* The progress report's rules, apart from the page that draws it: this app has
   no DOM test setup, so what can be wrong lives in a function with a test
   beside it. Nothing here touches React or the DOM. */

/** The two bodies the Ambitions page can draw. */
export type AmbitionsMode = 'steer' | 'report';

/** The URL name the mode is held under. */
export const VIEW = 'view';

/** The mode the address names. Report is `view=report` and nothing else; no
    `view`, or any other value, is Steer. */
export function reportView(params: URLSearchParams): AmbitionsMode {
  return params.get(VIEW) === 'report' ? 'report' : 'steer';
}

/** A copy of `params` naming `mode`: `view=report` for the report, and no
    `view` at all for Steer. Every other param is kept; the input is never
    mutated. */
export function withView(params: URLSearchParams, mode: AmbitionsMode): URLSearchParams {
  const next = new URLSearchParams(params);

  if (mode === 'report') next.set(VIEW, 'report');
  else next.delete(VIEW);

  return next;
}

/** Names as a sentence lists them: "A", "A and B", "A, B and C". */
function listed(names: string[]): string {
  if (names.length < 2) return names.join('');

  return `${names.slice(0, -1).join(', ')} and ${names[names.length - 1]}`;
}

/**
 * What the masthead calls the report. `projects` is the scope's own, or every
 * project where `isScoped` is false.
 *
 * One project is named, whether the scope names it or it is the only one held,
 * and is handed back as `only` so its logo can go before the name. Several in a
 * scope are listed by name; with no scope chosen they are "Every project".
 */
export function reportTitle<T extends { name: string }>(
  projects: readonly T[],
  isScoped: boolean,
): { title: string; only: T | null } {
  if (projects.length === 1) return { title: projects[0].name, only: projects[0] };
  if (!isScoped) return { title: 'Every project', only: null };

  return { title: listed(projects.map((project) => project.name)), only: null };
}

/** The days a report covers, both ends included, each at the reader's own
    midnight. */
export interface ReportPeriod {
  from: Date;
  to: Date;
}

/** The last two weeks: the reader's own today and the 13 days before it. Cut
    by calendar day, so a clock change inside it does not move an end. */
export function reportPeriod(now: Date): ReportPeriod {
  const [year, month, day] = [now.getFullYear(), now.getMonth(), now.getDate()];

  return { from: new Date(year, month, day - 13), to: new Date(year, month, day) };
}

/* A table of our own, and never the browser's locale: the report reads the
   same to everybody it is sent to, day then month. */
const MONTHS = [
  'January',
  'February',
  'March',
  'April',
  'May',
  'June',
  'July',
  'August',
  'September',
  'October',
  'November',
  'December',
] as const;

export const dayAndMonth = (date: Date): string => `${date.getDate()} ${MONTHS[date.getMonth()]}`;

/** "29 November 2026", on the reader's own day. */
export function reportDate(date: Date): string {
  return `${dayAndMonth(date)} ${date.getFullYear()}`;
}

/** A day as a figure says it: "30 Jan", on the reader's own day, with the year
    added only where it is not the year of `now` - "30 Jan 2027". */
export function shortDay(date: Date, now: Date): string {
  const day = `${date.getDate()} ${MONTHS[date.getMonth()].slice(0, 3)}`;

  return date.getFullYear() === now.getFullYear() ? day : `${day} ${date.getFullYear()}`;
}

/** A day in full, "30 January", on the reader's own day, with the year added
    only where it is not the year of `now` - "30 January 2027". */
export function longDay(date: Date, now: Date): string {
  return date.getFullYear() === now.getFullYear() ? dayAndMonth(date) : reportDate(date);
}

/** The reader's own day as a `<time>` element writes it: "2026-11-29". */
export function isoDay(date: Date): string {
  const two = (n: number) => String(n).padStart(2, '0');

  return `${date.getFullYear()}-${two(date.getMonth() + 1)}-${two(date.getDate())}`;
}

/** A period in words, saying once what both ends share: "16 – 29 November
    2026", "23 November – 6 December 2026", and both years where it crosses
    one. One day is that day alone: "29 November 2026". */
export function reportRange({ from, to }: ReportPeriod): string {
  if (isoDay(from) === isoDay(to)) return reportDate(to);

  if (from.getFullYear() !== to.getFullYear()) return `${reportDate(from)} – ${reportDate(to)}`;
  if (from.getMonth() !== to.getMonth()) return `${dayAndMonth(from)} – ${reportDate(to)}`;

  return `${from.getDate()} – ${reportDate(to)}`;
}
