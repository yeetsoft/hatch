/* The shapes more than one drawing wants: a star, a sparkle and a reindeer in flight. */
import { svgNode, type SvgNode } from './egg';

/** A star with `points` points, as a path, centred on (cx, cy). */
export function star(cx: number, cy: number, outer: number, inner = outer * 0.42, points = 5, turn = -90): string {
  const out: string[] = [];
  for (let i = 0; i < points * 2; i += 1) {
    const r = i % 2 === 0 ? outer : inner;
    const a = ((turn + (i * 180) / points) * Math.PI) / 180;
    out.push(`${(cx + r * Math.cos(a)).toFixed(2)} ${(cy + r * Math.sin(a)).toFixed(2)}`);
  }
  return `M${out.join('L')}Z`;
}

/** A four-point sparkle: a star with pinched waists. */
export const sparkle = (cx: number, cy: number, r: number): string => star(cx, cy, r, r * 0.28, 4, -90);

/** A reindeer in flight, facing right, about 30 wide: body, neck, head, antlers, four legs. */
export function reindeer(x: number, y: number, scale: number): SvgNode {
  const cream = 'var(--holiday-cream)';
  const line = (d: string, width: string) => svgNode('path', { d, fill: 'none', 'stroke-width': width });
  return svgNode(
    'g',
    { transform: `translate(${x} ${y}) scale(${scale})`, 'stroke-linecap': 'round', 'stroke-linejoin': 'round' },
    { fill: cream, stroke: cream },
    [
      svgNode('path', {
        d: 'M3 10C3 7.6 5 6.4 8 6.4H16C18.2 6.4 19.6 5.4 20.6 3.4L22.4 0.6L26.6 1.4L27.6 3.4L24.4 4.2C23.4 7.6 21.4 11.4 17.6 11.4H7C4.8 11.4 3 11.2 3 10Z',
        stroke: 'none',
      }),
      line('M22.6 0.8L21.6-3.6M21.9-1.8L19.6-3.4M24.2 0.6L25.4-3.2M24.9-1.4L27.2-2.6', '1.1'),
      line('M6.4 10.8L1.6 15.6M9.4 11L6.8 16.4M16 11L20.2 15.4M18.4 10.2L23.6 13.4', '1.5'),
      line('M3.2 8.6L0.8 6.6', '1.4'),
    ],
  );
}

/** A heart with its tip at the origin and its lobes above, about 2 wide and 2 tall. A shamrock's leaf is the same shape. */
export const HEART = 'M0 0C-.9-.7-1.2-1.2-.9-1.6C-.6-2-.1-1.8 0-1.3C.1-1.8 .6-2 .9-1.6C1.2-1.2 .9-.7 0 0Z';

/** A heart centred on (cx, cy), `k` the half of its width. */
export const heartAt = (cx: number, cy: number, k: number, style: Record<string, string>, attrs: Record<string, string> = {}): SvgNode =>
  svgNode('path', { d: HEART, transform: `translate(${cx} ${cy + k}) scale(${k})`, ...attrs }, style);

/** A three-leaf shamrock and its stem, centred on (cx, cy) and about 4k across. */
export const shamrock = (cx: number, cy: number, k: number, colour: string, opacity?: string): SvgNode =>
  svgNode('g', { transform: `translate(${cx} ${cy}) scale(${k})`, ...(opacity ? { opacity } : {}) }, { fill: colour }, [
    ...[0, 120, 240].map((turn) => svgNode('path', { d: HEART, transform: `rotate(${turn})` })),
    svgNode('path', { d: 'M0 0C.2 1.2 .7 2 1.6 2.6', fill: 'none', 'stroke-width': '.34', 'stroke-linecap': 'round' }, { stroke: colour }),
  ]);
