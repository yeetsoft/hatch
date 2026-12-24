/* The paper's tint: an OKLCH chroma and an absolute hue. holiday.css carries the figures it derives.
   The egg wears Santa's hat, pulled down to the crack. On the bar a sleigh and two reindeer cross toward a
   crescent moon, over a field of stars. */
import { svgNode, type EggCostume } from '../egg';
import type { HolidayOrnament } from '../ornament';
import { reindeer, sparkle } from '../shapes';
import { sack, sleigh, present } from '../flowIcons';

const red = 'var(--holiday-red)';
const snow = 'var(--holiday-white)';

const egg: EggCostume = {
  over: [
    svgNode('path', { d: 'M21 23C23 4 38-11 56-11C74-11 90-3 94 13C87 6 79 4 71 7C75 11 78 17 79 23Z' }, { fill: red }),
    svgNode('path', { d: 'M71 7C79 4 87 6 94 13C87 10 80 10 74 12C73 10 72 8 71 7Z' }, { fill: 'var(--holiday-red-deep)' }),
    svgNode('path', { d: 'M21 24Q50 33 79 24', fill: 'none', 'stroke-width': '11', 'stroke-linecap': 'round' }, { stroke: snow }),
    svgNode('circle', { cx: '93', cy: '17', r: '8' }, { fill: snow }),
  ],
};

const cream = 'var(--holiday-cream)';
const cloth = { fill: red };

const sledge = svgNode('g', { transform: 'translate(8 15)' }, { fill: cream }, [
  svgNode('path', { d: 'M2 2H6.4C6.6 7.6 9.6 11 15 11H21C23 11 24.2 9.8 24.2 7.8V5H30V11.4C30 16.4 26.6 19.4 21.6 19.4H15.4C8.8 19.4 2 15 2 8Z' }),
  svgNode('path', { d: 'M0 25.6H24C28.2 25.6 31 23.4 31.8 19.6', fill: 'none', 'stroke-width': '1.8', 'stroke-linecap': 'round' }, { stroke: cream }),
  svgNode('path', { d: 'M9 19.4V25.6M20 19.4V25.6', fill: 'none', 'stroke-width': '1.5' }, { stroke: cream }),
  // The sack, riding in the back.
  svgNode('path', { d: 'M7 3C5.4 -1 7 -6 11.6 -6.6C16 -7 18.6 -3.4 17.6 1.2C17 4 15 5.6 15 9H9.6C8.2 7.6 7.4 5.4 7 3Z' }, cloth),
  svgNode('path', { d: 'M9.6 -5.6L8.4 -9.6C10 -9 12.4 -9 14 -9.8L13.6 -6Z' }, cloth),
]);

/** A field of stars, x, y, radius and opacity, in a 360 wide tile. */
const stars = [
  [14, 9, 1.1, 0.9], [46, 33, 0.9, 0.6], [77, 14, 1.3, 0.8], [103, 40, 0.8, 0.55], [128, 7, 1, 0.7],
  [152, 27, 0.8, 0.5], [181, 12, 1.2, 0.85], [207, 38, 0.9, 0.6], [236, 20, 0.8, 0.5], [262, 6, 1.1, 0.8],
  [289, 31, 0.9, 0.55], [318, 15, 1.3, 0.85], [342, 41, 0.8, 0.5],
].map(([x, y, r, o]) => svgNode('circle', { cx: String(x), cy: String(y), r: String(r), opacity: String(o) }, { fill: cream }));

const glint = (x: number, y: number, r: number, opacity: string) =>
  svgNode('path', { d: sparkle(x, y, r), opacity }, { fill: 'var(--holiday-gold)' });

const ornament: HolidayOrnament = {
  width: 190,
  picture: [
    svgNode('path', { d: 'M168 6A11 11 0 1 0 178 24A9 9 0 0 1 168 6Z', opacity: '.95' }, { fill: 'var(--holiday-gold)' }),
    svgNode(
      'path',
      { d: 'M38 24C52 18 60 20 78 22M38 24C64 14 98 14 122 17', fill: 'none', 'stroke-width': '.9', opacity: '.75' },
      { stroke: cream },
    ),
    sledge,
    reindeer(70, 15, 1.05),
    reindeer(112, 9, 1.05),
  ],
  texture: { tile: [360, 48], nodes: [...stars, glint(60, 8, 3.4, '.9'), glint(250, 36, 3, '.8')] },
};

export default { id: 'christmas-eve', paper: { tint: 0.006, hue: 255 }, egg, ornament, icons: { waiting: sack, inFlight: sleigh, delivered: present } };
