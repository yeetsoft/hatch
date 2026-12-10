/* Relative time for the demo's sample.

   Every date in the sample is a marker - `ago('3h')` is the string `'@-3h'`,
   `ahead('2d')` is `'@+2d'` - and `resolveSample` turns each marker into an ISO
   date measured from the moment the page loads. The sample is frozen, but the
   board it paints never looks stale, however old the build is.

   Dates stay `string`, as `types.ts` has them: a marker is a string until it is
   resolved, so the sample compiles against the real shapes with nothing loosened. */

export type TimeUnit = 's' | 'm' | 'h' | 'd';

/** A count and a unit: `'90s'`, `'3h'`, `'1.5d'`. */
export type Offset = `${number}${TimeUnit}`;

const UNIT_MS: Record<TimeUnit, number> = { s: 1000, m: 60_000, h: 3_600_000, d: 86_400_000 };

const MARKER = /^@([+-])(\d+(?:\.\d+)?)([smhd])$/;

/** A time this long before the page loads. */
export function ago(offset: Offset): string {
  return `@-${offset}`;
}

/** A time this long after the page loads. */
export function ahead(offset: Offset): string {
  return `@+${offset}`;
}

/** A marker as milliseconds from the moment the page loads: negative for `ago`,
    positive for `ahead`. Lets the builders put authored items in time order
    before any date exists. A string that starts with `@` and is not a marker
    is a typo, and throws rather than reaching a page as text. */
export function offsetMs(marker: string): number {
  const parts = MARKER.exec(marker);
  if (parts === null) throw new Error(`Not a time marker: ${marker}`);
  const sign = parts[1] === '-' ? -1 : 1;
  const unit = parts[3];
  if (!isUnit(unit)) throw new Error(`Not a time marker: ${marker}`);
  return sign * Number(parts[2]) * UNIT_MS[unit];
}

/** One marker as an ISO date. */
function resolveMarker(marker: string, now: Date): string {
  return new Date(now.getTime() + offsetMs(marker)).toISOString();
}

function isUnit(unit: string): unit is TimeUnit {
  return unit in UNIT_MS;
}

/** The sample again, with every marker an ISO date measured from `now`. A copy:
    the frozen sample is left as it was, so each page load starts afresh. */
export function resolveSample<T>(sample: T, now: Date): T {
  const out: T = JSON.parse(JSON.stringify(sample), (_key, value) =>
    typeof value === 'string' && value.startsWith('@') ? resolveMarker(value, now) : value,
  );
  return out;
}
