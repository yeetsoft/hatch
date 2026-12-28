import { linePath } from '../lib/productPage';

const WIDTH = 260;
const HEIGHT = 60;

/** A value as the line's words say it. */
const words = (value: number) => value.toLocaleString('en-GB', { maximumFractionDigits: 4 });

/**
 * One value a week, as a line. Hand-cut SVG in the house's own tokens, as `ActivityGraph` is; what could be wrong is in
 * `lib/productPage.ts`. It is stretched to the width it is given, so the stroke carries `non-scaling-stroke`. It is
 * named for its first and last values, which is what a screen reader gets in place of the shape.
 */
export function ProductLine({
  name,
  values,
  domain,
}: {
  /** What the line is of: `Level`, or a number's name. */
  name: string;
  /** Oldest first, one a week; null where there was none yet. */
  values: readonly (number | null)[];
  domain?: readonly [number, number];
}) {
  const known = values.filter((v): v is number => v !== null);
  if (known.length === 0) return <p className="text-muted">No value in the last {values.length} weeks.</p>;

  return (
    <figure className="hatch-product-line">
      <svg
        viewBox={`0 -2 ${WIDTH} ${HEIGHT + 4}`}
        preserveAspectRatio="none"
        role="img"
        aria-label={`${name} over ${values.length} weeks: from ${words(known[0])} to ${words(known[known.length - 1])}`}
      >
        <path d={linePath(values, WIDTH, HEIGHT, domain)} vectorEffect="non-scaling-stroke" />
      </svg>
      <figcaption className="hatch-product-line__axis">
        <span>{values.length} weeks ago</span>
        <span>Now</span>
      </figcaption>
    </figure>
  );
}
