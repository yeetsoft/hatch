/* The paper's tint: an OKLCH chroma and an absolute hue. holiday.css carries the figures it derives.
   The egg wears a green hat with a gold buckle. On the bar a rainbow comes down to a pot of gold, among
   shamrocks, and small shamrocks lie under the whole bar. */
import { svgNode, type EggCostume } from '../egg';
import type { HolidayOrnament } from '../ornament';
import { shamrock } from '../shapes';
import { shamrock as shamrockIcon, rainbow, pot } from '../flowIcons';

const green = { fill: 'var(--holiday-shamrock)' };
const lime = 'var(--holiday-lime)';
const gold = { fill: 'var(--holiday-gold)' };

const egg: EggCostume = {
  over: [
    svgNode('path', { d: 'M30 22L33-10Q50-15 67-10L70 22Z' }, green),
    svgNode('path', { d: 'M31 12L32 3Q50-1 68 3L69 12Q50 8 31 12Z' }, { fill: 'var(--holiday-shamrock-deep)' }),
    svgNode('rect', { x: '44.5', y: '1', width: '11', height: '10', rx: '1.5', fill: 'none', 'stroke-width': '3' }, { stroke: 'var(--holiday-gold)' }),
    svgNode('path', { d: 'M16 23Q50 34 84 23', fill: 'none', 'stroke-width': '8', 'stroke-linecap': 'round' }, { stroke: 'var(--holiday-shamrock)' }),
  ],
};

/** One band of the rainbow, an arc over the pot's end of the picture. */
const band = (r: number, colour: string) =>
  svgNode('path', { d: `M${62 - r} 46A${r} ${r} 0 0 1 ${62 + r} 46`, fill: 'none', 'stroke-width': '4.6' }, { stroke: colour });

const coin = (cx: number, cy: number) => svgNode('circle', { cx: String(cx), cy: String(cy), r: '3' }, gold);

const clovers = [
  [14, 12, 1.5, '.5'], [52, 36, 1.2, '.4'], [88, 10, 1.4, '.5'], [127, 30, 1.6, '.42'], [166, 14, 1.3, '.5'],
  [203, 38, 1.5, '.45'], [236, 12, 1.4, '.5'], [28, 40, 1.1, '.35'],
].map(([x, y, k, o]) => shamrock(x as number, y as number, k as number, lime, o as string));

const ornament: HolidayOrnament = {
  width: 170,
  picture: [
    band(38, 'var(--holiday-red)'),
    band(33.4, 'var(--holiday-orange)'),
    band(28.8, 'var(--holiday-gold)'),
    band(24.2, 'var(--holiday-lime)'),
    band(19.6, 'var(--holiday-ice)'),
    // The pot, with its gold heaped over the rim.
    coin(116, 20),
    coin(124, 17),
    coin(132, 20),
    coin(120, 24),
    coin(128, 24),
    svgNode('path', { d: 'M107 26C107 24 108.6 23.4 110.4 23.4H133.6C135.4 23.4 137 24 137 26C137 28 135.4 28.6 133.6 28.6H110.4C108.6 28.6 107 28 107 26Z' }, { fill: 'var(--holiday-coal)' }),
    svgNode('path', { d: 'M110 30H134C136.4 31.6 138.6 35.4 138.6 38.4C138.6 43 131 45.6 122 45.6C113 45.6 105.4 43 105.4 38.4C105.4 35.4 107.6 31.6 110 30Z' }, { fill: 'var(--holiday-iron)' }),
    svgNode('path', { d: 'M109 35C114 33.8 118 33.6 122 33.6', fill: 'none', 'stroke-width': '1.2', 'stroke-linecap': 'round', opacity: '.6' }, { stroke: 'var(--holiday-cream)' }),
    shamrock(13, 33, 3.2, lime),
    shamrock(152, 24, 3.6, lime),
    shamrock(158, 40, 2.4, 'var(--holiday-shamrock)'),
  ],
  texture: { tile: [260, 48], nodes: clovers },
};

export default { id: 'st-patricks-day', paper: { tint: 0.006, hue: 150 }, egg, ornament, icons: { waiting: shamrockIcon, inFlight: rainbow, delivered: pot } };
