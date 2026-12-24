/* The paper's tint: an OKLCH chroma and an absolute hue. holiday.css carries the figures it derives.
   The egg is painted in pastel bands, and its crack is part of the pattern. On the bar three painted eggs
   sit in the grass, and tufts of grass and small eggs lie under the whole bar. */
import { svgNode, type EggCostume } from '../egg';
import type { HolidayOrnament } from '../ornament';
import { basket, rabbit, chick } from '../flowIcons';

const lilac = { fill: 'var(--holiday-lilac)' };
const blush = { fill: 'var(--holiday-blush)' };
const mint = 'var(--holiday-mint)';

/** A zigzag of `amp` high from x 8 to 92, as one path. */
const zigzag = (y: number, amp: number): string => {
  let d = `M8 ${y}`;
  for (let x = 8, up = true; x < 92; x += 7, up = !up) d += `L${x + 7} ${up ? y - amp : y}`;
  return d;
};

const egg: EggCostume = {
  over: [
    svgNode('g', { 'clip-path': 'url(#egg)' }, undefined, [
      svgNode('path', { d: 'M8 15Q50 23 92 15V25Q50 33 8 25Z' }, lilac),
      svgNode('path', { d: 'M8 58Q50 66 92 58V68Q50 76 8 68Z' }, blush),
      svgNode('path', { d: zigzag(80, 6), fill: 'none', 'stroke-width': '4', 'stroke-linejoin': 'round' }, { stroke: mint }),
      svgNode('path', { d: 'M8 86Q50 94 92 86V100H8Z' }, { fill: 'var(--holiday-gold)' }),
    ]),
    ...[30, 50, 70].map((x) => svgNode('circle', { cx: String(x), cy: x === 50 ? '67' : '65.5', r: '2.6' }, { fill: 'var(--holiday-egg-from)' })),
  ],
};

/** The shape of an egg, about its middle, `rx` wide and `ry` tall. */
const shell = (rx: number, ry: number) =>
  `M0 ${-ry}C${rx * 0.7} ${-ry} ${rx} ${-ry * 0.2} ${rx} ${ry * 0.35}C${rx} ${ry * 0.85} ${rx * 0.55} ${ry} 0 ${ry}C${-rx * 0.55} ${ry} ${-rx} ${ry * 0.85} ${-rx} ${ry * 0.35}C${-rx} ${-ry * 0.2} ${-rx * 0.7} ${-ry} 0 ${-ry}Z`;

/** A painted egg, with two bands cut to its shape. */
function painted(id: string, cx: number, cy: number, rx: number, ry: number, base: string, band: string, stripe: string) {
  return svgNode('g', { transform: `translate(${cx} ${cy})` }, undefined, [
    svgNode('clipPath', { id }, undefined, [svgNode('path', { d: shell(rx, ry) })]),
    svgNode('path', { d: shell(rx, ry) }, { fill: base }),
    svgNode('g', { 'clip-path': `url(#${id})` }, undefined, [
      svgNode('rect', { x: String(-rx), y: String(-ry * 0.3), width: String(rx * 2), height: String(ry * 0.4) }, { fill: band }),
      svgNode('path', { d: `M${-rx} ${ry * 0.5}L${-rx * 0.5} ${ry * 0.28}L0 ${ry * 0.5}L${rx * 0.5} ${ry * 0.28}L${rx} ${ry * 0.5}`, fill: 'none', 'stroke-width': '1.6', 'stroke-linejoin': 'round' }, { stroke: stripe }),
    ]),
  ]);
}

/** A tuft of blades standing from (x, 48), `h` tall. */
const tuft = (x: number, h: number, colour: string, width = 1.5) =>
  svgNode('path', { d: `M${x - 4} 48Q${x - 3} ${48 - h * 0.6} ${x - 5.4} ${48 - h}M${x} 48Q${x} ${48 - h * 0.7} ${x + 0.6} ${48 - h * 1.15}M${x + 4} 48Q${x + 3} ${48 - h * 0.6} ${x + 5.6} ${48 - h * 0.9}`, fill: 'none', 'stroke-width': String(width), 'stroke-linecap': 'round' }, { stroke: colour });

const dot = (cx: number, cy: number, colour: string, opacity: string) =>
  svgNode('path', { d: shell(2.2, 2.9), transform: `translate(${cx} ${cy})`, opacity }, { fill: colour });

const ornament: HolidayOrnament = {
  width: 150,
  picture: [
    tuft(12, 12, 'var(--holiday-grass-deep)'),
    tuft(66, 9, 'var(--holiday-grass-deep)'),
    tuft(120, 11, 'var(--holiday-grass-deep)'),
    painted('one', 28, 33, 11, 15, 'var(--holiday-lilac)', 'var(--holiday-gold)', 'var(--holiday-white)'),
    painted('two', 72, 35, 10, 13.5, 'var(--holiday-blush)', 'var(--holiday-lilac)', 'var(--holiday-mint)'),
    painted('three', 110, 32, 11.5, 15.5, 'var(--holiday-mint)', 'var(--holiday-blush)', 'var(--holiday-white)'),
    svgNode('path', { d: 'M0 48V44Q8 41 16 44T32 44T48 44T64 44T80 44T96 44T112 44T128 44T144 44T150 43V48Z' }, { fill: 'var(--holiday-grass)' }),
    tuft(44, 12, 'var(--holiday-grass)', 1.7),
    tuft(92, 13, 'var(--holiday-grass)', 1.7),
    tuft(138, 11, 'var(--holiday-grass)', 1.7),
  ],
  texture: {
    tile: [240, 48],
    nodes: [
      tuft(20, 7, 'var(--holiday-grass)', 1.1),
      tuft(78, 8, 'var(--holiday-grass)', 1.1),
      tuft(150, 6, 'var(--holiday-grass)', 1.1),
      tuft(210, 8, 'var(--holiday-grass)', 1.1),
      dot(40, 14, 'var(--holiday-lilac)', '.5'),
      dot(104, 9, 'var(--holiday-blush)', '.5'),
      dot(130, 34, 'var(--holiday-mint)', '.45'),
      dot(176, 16, 'var(--holiday-gold)', '.5'),
      dot(226, 30, 'var(--holiday-lilac)', '.45'),
    ],
  },
};

export default { id: 'easter', paper: { tint: 0.006, hue: 295 }, egg, ornament, icons: { waiting: basket, inFlight: rabbit, delivered: chick } };
