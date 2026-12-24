/* The paper's tint: an OKLCH chroma and an absolute hue. holiday.css carries the figures it derives.
   The egg wears Santa's hat, pulled down to the crack. */
import { svgNode, type EggCostume } from '../egg';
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

export default { id: 'christmas-eve', paper: { tint: 0.006, hue: 255 }, egg, icons: { waiting: sack, inFlight: sleigh, delivered: present } };
