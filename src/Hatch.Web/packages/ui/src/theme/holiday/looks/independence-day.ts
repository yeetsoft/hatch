/* The paper's tint: an OKLCH chroma and an absolute hue. holiday.css carries the figures it derives.
   The egg has stars on a blue cap and stripes on the shell, and keeps its own shell in the tab. On the bar a string
   of bunting hangs in swags, over a field of small white stars. */
import { svgNode, type EggCostume } from '../egg';
import type { HolidayOrnament } from '../ornament';
import { star } from '../shapes';
import { sparkler, rocket, burst } from '../flowIcons';

const white = { fill: 'var(--holiday-white)' };
const blue = { fill: 'var(--holiday-flag-blue)' };
const red = { fill: 'var(--holiday-poppy)' };

const stripe = (y: number) => svgNode('path', { d: `M8 ${y}Q50 ${y + 7} 92 ${y}V${y + 7}Q50 ${y + 14} 8 ${y + 7}Z` }, red);

const egg: EggCostume = {
  shell: ['var(--holiday-egg-from)', 'var(--holiday-egg-to)'],
  over: [
    svgNode('g', { 'clip-path': 'url(#egg)' }, undefined, [svgNode('rect', { x: '0', y: '0', width: '100', height: '46' }, blue), stripe(58), stripe(72), stripe(86)]),
    svgNode('path', { d: star(38, 20, 6.5) }, white),
    svgNode('path', { d: star(60, 14, 5.5) }, white),
    svgNode('path', { d: star(62, 30, 5) }, white),
  ],
};

/** The point on a swag from (x0, 6) to (x1, 6) that droops to `sag` at its middle, `t` of the way along. */
function swagAt(x0: number, x1: number, sag: number, t: number): [number, number] {
  const mid = (x0 + x1) / 2;
  const y = (1 - t) * (1 - t) * 6 + 2 * (1 - t) * t * (6 + sag) + t * t * 6;
  return [(1 - t) * (1 - t) * x0 + 2 * (1 - t) * t * mid + t * t * x1, y];
}

const swags: [number, number][] = [
  [2, 86],
  [86, 168],
];

const flags = swags.flatMap(([x0, x1], swag) =>
  [0.14, 0.32, 0.5, 0.68, 0.86].map((t, i) => {
    const [x, y] = swagAt(x0, x1, 18, t);
    const colour = [{ fill: 'var(--holiday-red)' }, white, blue][(swag * 5 + i) % 3];
    return svgNode('path', { d: `M${(x - 6).toFixed(1)} ${(y - 0.6).toFixed(1)}H${(x + 6).toFixed(1)}L${x.toFixed(1)} ${(y + 14).toFixed(1)}Z` }, colour);
  }),
);

const ornament: HolidayOrnament = {
  width: 170,
  picture: [
    ...swags.map(([x0, x1]) =>
      svgNode('path', { d: `M${x0} 6Q${(x0 + x1) / 2} 30 ${x1} 6`, fill: 'none', 'stroke-width': '1.1', opacity: '.8' }, { stroke: 'var(--holiday-cream)' }),
    ),
    ...flags,
  ],
  texture: {
    tile: [240, 48],
    nodes: [
      [18, 12, 2.6], [64, 36, 2], [104, 10, 2.2], [146, 32, 2.8], [186, 14, 2], [220, 38, 2.4],
    ].map(([x, y, r]) => svgNode('path', { d: star(x, y, r), opacity: '.45' }, white)),
  },
};

export default { id: 'independence-day', paper: { tint: 0.005, hue: 265 }, egg, ornament, icons: { waiting: sparkler, inFlight: rocket, delivered: burst } };
