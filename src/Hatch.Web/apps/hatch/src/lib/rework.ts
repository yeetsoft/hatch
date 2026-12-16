import { moneyPhrase } from './workLog';

/** What the pull-request cells of a trunk project say: it has no pull requests,
    which is not the same as none having merged. */
export const NO_TRUNK_PRS = 'none - lands on the trunk';

/** How a figure is judged. `rework` is worse when it rises; `volume` is how
    much happened, which is never worse for being more. */
export type ChangeKind = 'rework' | 'volume';

/** The word a change is coloured by. `same` is also the uncoloured volume. */
export type Tone = 'worse' | 'better' | 'same';

/** One figure against the same figure a window before. Every part is null when
    either side is: a missing figure compares with nothing. `percent` is also
    null when the window before was 0, which has no percentage to give. */
export interface Change {
  diff: number | null;
  percent: number | null;
  tone: Tone | null;
}

/** Float noise from subtracting two rates, thrown away before the sign is read. */
const round = (n: number, places: number): number => {
  const scale = 10 ** places;

  return Math.round(n * scale) / scale;
};

/** This window against the window before it. */
export function compare(current: number | null, previous: number | null, kind: ChangeKind): Change {
  if (current === null || previous === null) return { diff: null, percent: null, tone: null };

  const diff = round(current - previous, 6);
  const percent = previous === 0 ? null : Math.round((diff / previous) * 100);

  if (kind === 'volume' || diff === 0) return { diff, percent, tone: 'same' };

  return { diff, percent, tone: diff > 0 ? 'worse' : 'better' };
}

/** A whole number, as a count reads. */
export const whole = (n: number): string => String(n);

/** One decimal place, as a per-ticket or per-pull-request rate reads. */
export const oneDecimal = (n: number): string => n.toFixed(1);

/** Dollars, as the rest of the app says them. */
export const dollars = (n: number): string => moneyPhrase(n);

/** A figure as a cell says it: a missing one reads "none", never 0. */
export const cellWords = (value: number | null, format: (n: number) => string): string =>
  value === null ? 'none' : format(value);

/** A change in words. The glyph is the direction and the sign the amount, so
    the colour beside them is never the only signal: "▲ +2 (+25%)", "▼ -1",
    "no change", or "-" where there is nothing to compare. */
export function changeWords(change: Change, format: (n: number) => string): string {
  if (change.diff === null) return '-';
  if (change.diff === 0) return 'no change';

  const up = change.diff > 0;
  const sign = up ? '+' : '-';
  const amount = `${sign}${format(Math.abs(change.diff))}`;
  const percent = change.percent === null ? '' : ` (${change.percent > 0 ? '+' : ''}${change.percent}%)`;

  return `${up ? '▲' : '▼'} ${amount}${percent}`;
}
