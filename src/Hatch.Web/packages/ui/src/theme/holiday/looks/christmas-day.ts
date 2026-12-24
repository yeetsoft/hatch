/* The paper's tint: an OKLCH chroma and an absolute hue. holiday.css carries the figures it derives.
   The egg is tied with a ribbon, a bow on top. On the bar a small tree and three presents stand on a string
   of lights. */
import { svgNode, type EggCostume } from '../egg';
import type { HolidayOrnament } from '../ornament';
import { star } from '../shapes';
import { sack, sleigh, present } from '../flowIcons';

const red = { fill: 'var(--holiday-red)' };
const deep = { fill: 'var(--holiday-red-deep)' };
const gold = { fill: 'var(--holiday-gold)' };

const egg: EggCostume = {
  over: [
    svgNode('g', { 'clip-path': 'url(#egg)' }, undefined, [
      svgNode('rect', { x: '43.5', y: '-2', width: '13', height: '102' }, red),
      svgNode('path', { d: 'M10 63Q50 73 90 63V76Q50 86 10 76Z' }, red),
      svgNode('rect', { x: '48.6', y: '-2', width: '2.8', height: '102', opacity: '.85' }, gold),
      svgNode('path', { d: 'M10 68.4Q50 78.4 90 68.4V71Q50 81 10 71Z', opacity: '.85' }, gold),
    ]),
    svgNode('path', { d: 'M50 7C41-9 20-9 23 5C25 15 41 14 50 7Z' }, red),
    svgNode('path', { d: 'M50 7C59-9 80-9 77 5C75 15 59 14 50 7Z' }, red),
    svgNode('path', { d: 'M50 7C43 0 33-2 29 4C33 3 42 5 50 7Z' }, deep),
    svgNode('path', { d: 'M50 7C57 0 67-2 71 4C67 3 58 5 50 7Z' }, deep),
    svgNode('path', { d: 'M47 9L33 22L40 23L39 30L52 12Z' }, red),
    svgNode('path', { d: 'M53 9L67 22L60 23L61 30L48 12Z' }, red),
    svgNode('circle', { cx: '50', cy: '7.5', r: '5.6' }, gold),
  ],
};

const white = { fill: 'var(--holiday-white)' };
const cream = { fill: 'var(--holiday-cream)' };
const lime = { fill: 'var(--holiday-lime)' };
const wire = 'var(--holiday-wire)';

/** A present: a box, its lid, the ribbon down both and a bow on top. */
function parcel(x: number, y: number, w: number, h: number, paper: Record<string, string>, ribbon: Record<string, string>) {
  const rect = (rx: number, ry: number, width: number, height: number, style: Record<string, string>, round?: string) =>
    svgNode('rect', { x: String(rx), y: String(ry), width: String(width), height: String(height), ...(round ? { rx: round } : {}) }, style);
  const middle = x + w / 2;
  return svgNode('g', {}, undefined, [
    rect(x, y, w, h, paper, '1.2'),
    rect(middle - 1.3, y, 2.6, h, ribbon),
    rect(x - 1, y - 1, w + 2, 3.4, paper, '1'),
    rect(middle - 1.3, y - 1, 2.6, 3.4, ribbon),
    svgNode('path', { d: `M${middle} ${y - 1}c-1.6-3.4-5.4-4-5.6-1.6c-.1 1.6 2.6 2 5.6 1.6c3 .4 5.7 0 5.6-1.6c-.2-2.4-4-1.8-5.6 1.6Z` }, ribbon),
  ]);
}

const bauble = (cx: number, cy: number, r: string, style: Record<string, string>) =>
  svgNode('circle', { cx: String(cx), cy: String(cy), r }, style);

/** Every span of wire sags, and a bulb hangs from the low point of each. */
const spans = Array.from({ length: 8 }, (_, i) => `Q${i * 24 + 12} 43.4 ${i * 24 + 24} 38.6`).join('');

const bulbs = [red, gold, white, lime, red, gold, white, lime].flatMap((colour, i) => {
  const x = 12 + i * 24;
  return [
    svgNode('path', { d: `M${x - 1.3} 41.4H${x + 1.3}V42.8H${x - 1.3}Z` }, { fill: wire }),
    svgNode('ellipse', { cx: String(x), cy: '44.9', rx: '1.9', ry: '2.4' }, colour),
  ];
});

const ornament: HolidayOrnament = {
  width: 130,
  picture: [
    svgNode('path', { d: 'M27 6L36 17H32L40 26H35L44 36H10L19 26H14L22 17H18Z' }, { fill: 'var(--holiday-tree)' }),
    svgNode('path', { d: star(27, 5.4, 4.6) }, gold),
    bauble(24, 21, '1.7', red),
    bauble(31, 29, '1.7', gold),
    bauble(20, 31.5, '1.7', white),
    bauble(35, 33, '1.7', red),
    bauble(28, 14, '1.4', white),
    parcel(52, 23, 17, 13, red, gold),
    parcel(75, 27, 13, 9, cream, red),
    parcel(95, 20, 19, 16, gold, red),
  ],
  texture: {
    tile: [192, 48],
    nodes: [svgNode('path', { d: `M0 38.6${spans}`, fill: 'none', 'stroke-width': '.9', opacity: '.85' }, { stroke: wire }), ...bulbs],
  },
};

export default { id: 'christmas-day', paper: { tint: 0.006, hue: 85 }, egg, ornament, icons: { waiting: sack, inFlight: sleigh, delivered: present } };
