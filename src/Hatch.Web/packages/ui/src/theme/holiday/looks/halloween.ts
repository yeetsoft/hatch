/* The paper's tint: an OKLCH chroma and an absolute hue. holiday.css carries the figures it derives.
   The egg is an orange jack-o'-lantern whose crack is its lid, and keeps its own shell in the tab. On the bar a moon
   and a few bats cross the sky, over a field of small bats. */
import { svgNode, type EggCostume, type SvgNode } from '../egg';
import type { HolidayOrnament } from '../ornament';
import { cauldron, broomstick, sweet } from '../flowIcons';

const face = { fill: 'var(--holiday-face)' };
const orange = { fill: 'var(--holiday-pumpkin)' };

const egg: EggCostume = {
  shell: ['var(--holiday-pumpkin)', 'var(--holiday-pumpkin-deep)'],
  over: [
    svgNode('path', { d: 'M30 60L40 56L38 68Z' }, face),
    svgNode('path', { d: 'M70 60L60 56L62 68Z' }, face),
    svgNode('path', { d: 'M30 76L37 80L43 75L50 81L57 75L63 80L70 76Q62 91 50 91Q38 91 30 76Z' }, face),
    svgNode('path', { d: 'M46 7L48-6Q53-8 56-4L54 7Z' }, { fill: 'var(--holiday-stem)' }),
  ],
};

/** A bat with its wings spread, about 20 wide, from its ears down. */
const BAT =
  'M10 3.2L11.2 1.6L11.6 3.6C13.4 3.6 15.6 4.4 20 7.2C18 7.4 17 8.2 16.6 9.6C15.8 8.6 14.6 8.4 13.6 9.2C13 8 11.8 7.4 10 7.6C8.2 7.4 7 8 6.4 9.2C5.4 8.4 4.2 8.6 3.4 9.6C3 8.2 2 7.4 0 7.2C4.4 4.4 6.6 3.6 8.4 3.6L8.8 1.6Z';

const bat = (x: number, y: number, scale: number, opacity?: string): SvgNode =>
  svgNode('path', { d: BAT, transform: `translate(${x} ${y}) scale(${scale})`, ...(opacity ? { opacity } : {}) }, orange);

const ornament: HolidayOrnament = {
  width: 160,
  picture: [
    svgNode('path', { d: 'M138 6A12 12 0 1 0 148 26A9.6 9.6 0 0 1 138 6Z' }, { fill: 'var(--holiday-sun)' }),
    bat(16, 22, 1.5),
    bat(58, 8, 1.1),
    bat(86, 28, 1.3),
    bat(112, 12, 0.9),
  ],
  texture: {
    tile: [220, 48],
    nodes: [bat(16, 30, 0.45, '.5'), bat(70, 8, 0.4, '.45'), bat(118, 34, 0.5, '.5'), bat(170, 14, 0.42, '.45')],
  },
};

export default { id: 'halloween', paper: { tint: 0.005, hue: 300 }, egg, ornament, icons: { waiting: cauldron, inFlight: broomstick, delivered: sweet } };
