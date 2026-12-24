/* The paper's tint: an OKLCH chroma and an absolute hue. holiday.css carries the figures it derives.
   The egg has a turkey's face in front of a fan of six feathers, and keeps the blue shell in the tab. On the bar two
   pumpkins and a few leaves stand over a field of falling leaves. */
import { svgNode, type EggCostume, type SvgNode } from '../egg';
import type { HolidayOrnament } from '../ornament';
import { acorn, fallingLeaf, pie } from '../flowIcons';

const gold = 'var(--holiday-gold)';
const amber = 'var(--holiday-amber)';
const coral = 'var(--holiday-coral)';

/** Six feathers, turned about the egg's middle: -50 to 50 degrees puts the fan between x -17 and 117. */
const feathers = (
  [
    [-50, coral],
    [-30, amber],
    [-10, gold],
    [10, amber],
    [30, gold],
    [50, coral],
  ] as const
).map(([turn, colour]) =>
  svgNode('ellipse', { cx: '50', cy: '10', rx: '12', ry: '34', transform: `rotate(${turn} 50 62)` }, { fill: colour }),
);

const egg: EggCostume = {
  under: feathers,
  over: [
    svgNode('circle', { cx: '42', cy: '62', r: '3' }, { fill: 'var(--holiday-face)' }),
    svgNode('circle', { cx: '58', cy: '62', r: '3' }, { fill: 'var(--holiday-face)' }),
    svgNode('path', { d: 'M44 69H56L50 78Z' }, { fill: amber }),
    svgNode('path', { d: 'M52 76C56 78 56 86 52 87C49 86 49 80 52 76Z' }, { fill: 'var(--holiday-poppy)' }),
  ],
};

/** A pumpkin: three ribs, a stem and a curl. */
function pumpkin(x: number, y: number, w: number, h: number): SvgNode {
  const rib = (cx: number, rx: number, colour: string) =>
    svgNode('ellipse', { cx: String(cx), cy: String(y + h / 2), rx: String(rx), ry: String(h / 2) }, { fill: colour });
  return svgNode('g', {}, undefined, [
    rib(x + w * 0.28, w * 0.28, 'var(--holiday-pumpkin-deep)'),
    rib(x + w * 0.72, w * 0.28, 'var(--holiday-pumpkin-deep)'),
    rib(x + w * 0.5, w * 0.24, 'var(--holiday-pumpkin)'),
    svgNode('path', { d: `M${x + w / 2 - 1.6} ${y + 1}L${x + w / 2 - 0.8} ${y - 5}H${x + w / 2 + 2.2}L${x + w / 2 + 1.6} ${y + 1}Z` }, { fill: 'var(--holiday-stem)' }),
  ]);
}

/** A leaf, pointing up from (x, y), `size` tall, turned `turn` degrees. */
const LEAF = 'M0 0C-5 -4 -5 -10 0 -15C5 -10 5 -4 0 0Z';
const leaf = (x: number, y: number, size: number, turn: number, colour: string, opacity?: string): SvgNode =>
  svgNode(
    'path',
    { d: LEAF, transform: `translate(${x} ${y}) rotate(${turn}) scale(${size / 15})`, ...(opacity ? { opacity } : {}) },
    { fill: colour },
  );

const ornament: HolidayOrnament = {
  width: 170,
  picture: [
    pumpkin(8, 14, 36, 24),
    pumpkin(48, 24, 26, 18),
    leaf(92, 40, 22, -20, coral),
    leaf(110, 38, 18, 18, amber),
    leaf(128, 40, 24, -8, gold),
    leaf(148, 36, 16, 28, coral),
  ],
  texture: {
    tile: [200, 48],
    nodes: [
      leaf(16, 18, 10, 30, amber, '.5'),
      leaf(62, 40, 9, -40, coral, '.45'),
      leaf(108, 16, 11, 70, gold, '.5'),
      leaf(150, 38, 9, -20, amber, '.45'),
      leaf(184, 12, 10, 50, coral, '.45'),
    ],
  },
};

export default { id: 'thanksgiving', paper: { tint: 0.006, hue: 55 }, egg, ornament, icons: { waiting: acorn, inFlight: fallingLeaf, delivered: pie } };
