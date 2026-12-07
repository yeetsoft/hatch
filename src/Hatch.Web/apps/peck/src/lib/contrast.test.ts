/* Every text pair Peck's look draws, held to WCAG's 4.5:1 for body text, in
   light and in dark. The luminance math is restated here, as apps/site's
   contrast test restates it, so this plain-Node test does not load @hatch/ui. */
import { describe, expect, it } from 'vitest';
import { blockAfter, css, dark, light } from './readTokens';

type Rgb = [number, number, number];

/** `#rrggbb` or `rgba(r, g, b, a)`, as red, green, blue and alpha. */
function parse(colour: string): [...Rgb, number] {
  if (colour.startsWith('#')) {
    const [r, g, b] = [1, 3, 5].map((at) => parseInt(colour.slice(at, at + 2), 16));
    return [r, g, b, 1];
  }
  const parts = /^rgba\(\s*(\d+),\s*(\d+),\s*(\d+),\s*([\d.]+)\s*\)$/.exec(colour);
  if (!parts) throw new Error(`cannot read ${colour}`);
  return [Number(parts[1]), Number(parts[2]), Number(parts[3]), Number(parts[4])];
}

/** A translucent colour laid over an opaque one, as the browser paints it. */
function over(top: string, under: string): Rgb {
  const [r, g, b, a] = parse(top);
  const [ur, ug, ub] = parse(under);
  return [r * a + ur * (1 - a), g * a + ug * (1 - a), b * a + ub * (1 - a)];
}

function luminance(colour: Rgb): number {
  const [r, g, b] = colour.map((channel) => {
    const c = channel / 255;
    return c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}

function contrast(a: Rgb, b: Rgb): number {
  const [lighter, darker] = [luminance(a), luminance(b)].sort((x, y) => y - x);
  return (lighter + 0.05) / (darker + 0.05);
}

/** A token as painted: a translucent one lies over the page's background. */
function painted(block: Record<string, string>, token: string): Rgb {
  return over(block[token], block['--background']);
}

const PAIRS: [string, string][] = [
  ['--ink', '--background'],
  ['--ink', '--card'],
  ['--muted', '--background'],
  ['--muted', '--card'],
  ['--on-accent', '--accent'],
  // The strip's no-signal, signed-out and needs-you states: the page's colour on ink.
  ['--background', '--ink'],
  ['--accent-text', '--background'],
  ['--accent-text', '--card'],
  ['--accent-text', '--accent-wash'],
  // The words of an agent's draft, on its card, and the ink of its "I sent it" button, which has no fill of its own.
  ['--ink', '--accent-wash'],
  // The report's chosen period: the masthead's colour on an ink fill.
  ['--masthead', '--ink'],
];

const night = blockAfter(css, /\[data-look='night'\]\s*\{/);
const day = blockAfter(css, /\[data-look='day'\]\s*\{/);
const orange = blockAfter(css, /\[data-look='orange'\]\s*\{/);

describe('contrast', () => {
  it('composites the dark accent wash over the background, not over black', () => {
    const [r] = painted(dark, '--accent-wash');
    expect(r).toBeGreaterThan(0x14);
    expect(r).toBeLessThan(0xff);
  });

  for (const [scheme, block] of [
    ['light', light],
    ['dark', dark],
  ] as const) {
    for (const [fg, bg] of PAIRS) {
      it(`${scheme}: ${fg} on ${bg} is at least 4.5:1`, () => {
        expect(contrast(painted(block, fg), painted(block, bg))).toBeGreaterThanOrEqual(4.5);
      });
    }

    it(`${scheme}: ink on the masthead is at least 4.5:1`, () => {
      expect(contrast(painted(block, '--ink'), painted(block, '--masthead'))).toBeGreaterThanOrEqual(4.5);
    });
  }

  // The chart's bars are marks, not text: WCAG asks 3:1 of a mark against what it sits on (1.4.11), here the card.
  const MARKS: [string, string, string, number][] = [
    ['light', '--came-in', '--card', 3.8],
    ['light', '--went-out', '--card', 6.0],
    ['dark', '--came-in', '--card', 5.4],
    ['dark', '--went-out', '--card', 5.3],
  ];
  for (const [scheme, mark, bg, measured] of MARKS) {
    it(`${scheme}: ${mark} on ${bg} is at least 3:1, and ${measured}:1 as measured`, () => {
      const block = scheme === 'light' ? light : dark;
      const ratio = contrast(painted(block, mark), painted(block, bg));
      expect(ratio).toBeGreaterThanOrEqual(3);
      expect(Math.round(ratio * 10) / 10).toBe(measured);
    });
  }

  it('dark: the two colours are almost one lightness, 1.03:1, so place, the legend and the numbers tell them apart', () => {
    const ratio = contrast(painted(dark, '--came-in'), painted(dark, '--went-out'));
    expect(Math.round(ratio * 100) / 100).toBe(1.03);
  });

  it('keeps the accent orange off the chart: it is 3.07:1 on the light card', () => {
    expect(Math.round(contrast(painted(light, '--accent'), painted(light, '--card')) * 100) / 100).toBe(3.07);
  });

  for (const [look, block] of [
    ['night', night],
    ['day', day],
  ] as const) {
    for (const [fg, bg] of PAIRS) {
      it(`${look}: ${fg} on ${bg} is at least 4.5:1`, () => {
        expect(contrast(painted(block, fg), painted(block, bg))).toBeGreaterThanOrEqual(4.5);
      });
    }
  }

  // Orange's pairs, as measured on HA-3037: ink on the background 6.00, ink on
  // the card 5.06, light on the primary 17.50. Muted and accent text are ink there.
  const ORANGE_PAIRS: [string, string, number][] = [
    ['--ink', '--background', 6.0],
    ['--ink', '--card', 5.06],
    ['--muted', '--background', 6.0],
    ['--muted', '--card', 5.06],
    ['--accent-text', '--background', 6.0],
    ['--accent-text', '--card', 5.06],
    ['--accent-text', '--accent-wash', 5.06],
    ['--ink', '--accent-wash', 5.06],
    ['--on-accent', '--accent', 6.0],
    ['--ink', '--masthead', 6.0],
    ['--on-primary', '--primary', 17.5],
  ];
  for (const [fg, bg, measured] of ORANGE_PAIRS) {
    it(`orange: ${fg} on ${bg} is at least 4.5:1, and ${measured}:1 as measured`, () => {
      const ratio = contrast(painted(orange, fg), painted(orange, bg));
      expect(ratio).toBeGreaterThanOrEqual(4.5);
      expect(Math.round(ratio * 100) / 100).toBe(measured);
    });
  }

  it('orange: fails white on the orange, so no text is white there', () => {
    const white: Rgb = [255, 255, 255];
    expect(contrast(white, painted(orange, '--background'))).toBeLessThan(4.5);
    expect(contrast(white, painted(orange, '--card'))).toBeLessThan(4.5);
    for (const token of ['--ink', '--muted', '--accent-text', '--on-accent', '--on-primary']) {
      expect(parse(orange[token]).slice(0, 3)).not.toEqual(white);
    }
  });

  it('keeps white off the accent: ink clears where white would not', () => {
    expect(contrast([255, 255, 255], painted(light, '--accent'))).toBeLessThan(4.5);
    expect(contrast(painted(light, '--on-accent'), painted(light, '--accent'))).toBeGreaterThanOrEqual(4.5);
  });
});
