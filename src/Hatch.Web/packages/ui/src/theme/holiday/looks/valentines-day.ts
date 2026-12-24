/* The paper's tint: an OKLCH chroma and an absolute hue. holiday.css carries the figures it derives.
   The egg wears a heart on its shell. On the bar an arrow goes through a heart, beside a sealed letter, and
   hearts and small letters drift under the whole bar. */
import { svgNode, type EggCostume } from '../egg';
import type { HolidayOrnament } from '../ornament';
import { heartAt } from '../shapes';
import { envelope, arrow, heart } from '../flowIcons';

const red = { fill: 'var(--holiday-heart)' };
const rose = 'var(--holiday-rose)';
const cream = 'var(--holiday-cream)';

const egg: EggCostume = {
  over: [svgNode('path', { d: 'M50 88C34 75 27 66 33 58C38 52 47 55 50 62C53 55 62 52 67 58C73 66 66 75 50 88Z' }, red)],
};

/** A letter drawn in outline: a box and the V of its flap. */
const letter = (x: number, y: number, w: number, h: number, opacity: string) =>
  svgNode('g', { fill: 'none', 'stroke-width': '.9', 'stroke-linejoin': 'round', opacity }, { stroke: cream }, [
    svgNode('rect', { x: String(x), y: String(y), width: String(w), height: String(h), rx: '1.2' }),
    svgNode('path', { d: `M${x} ${y + 1}L${x + w / 2} ${y + h * 0.58}L${x + w} ${y + 1}` }),
  ]);

const hearts = [
  [12, 12, 2.6, '.5'], [47, 33, 3.2, '.4'], [83, 11, 2.2, '.55'], [121, 36, 2.8, '.42'], [158, 15, 3, '.5'],
  [196, 38, 2.4, '.45'], [221, 10, 2.8, '.4'],
].map(([x, y, k, o]) => heartAt(x as number, y as number, k as number, { fill: rose }, { opacity: o as string }));

const ornament: HolidayOrnament = {
  width: 150,
  picture: [
    // The arrow, from its feathers up to its head.
    svgNode('path', { d: 'M9 40L56 11', fill: 'none', 'stroke-width': '1.7', 'stroke-linecap': 'round' }, { stroke: cream }),
    svgNode('path', { d: 'M9 40L8.6 33.6M9 40L15.2 39.4M14 37L13.6 31.6M14 37L19.2 36.4', fill: 'none', 'stroke-width': '1.5', 'stroke-linecap': 'round' }, { stroke: cream }),
    heartAt(33, 27, 14, red),
    svgNode('path', { d: 'M56 11L46 13.4L51.2 21.6Z' }, { fill: cream }),
    // A letter, sealed with a heart.
    svgNode('g', { transform: 'rotate(-7 100 27)' }, undefined, [
      svgNode('rect', { x: '82', y: '15', width: '38', height: '25', rx: '2.4' }, { fill: cream }),
      svgNode('path', { d: 'M83 17L101 30L119 17', fill: 'none', 'stroke-width': '1.5', 'stroke-linejoin': 'round' }, { stroke: 'var(--holiday-heart-deep)' }),
      heartAt(101, 30, 4.4, red),
    ]),
    heartAt(77, 11, 4, { fill: rose }),
    heartAt(134, 13, 6, { fill: 'var(--holiday-pink)' }),
    heartAt(130, 38, 3.8, { fill: rose }),
    heartAt(66, 40, 3, { fill: rose }, { opacity: '.8' }),
  ],
  texture: { tile: [240, 48], nodes: [...hearts, letter(24, 30, 9, 6, '.35'), letter(104, 14, 9, 6, '.35'), letter(176, 22, 9, 6, '.32')] },
};

export default { id: 'valentines-day', paper: { tint: 0.006, hue: 350 }, egg, ornament, icons: { waiting: envelope, inFlight: arrow, delivered: heart } };
