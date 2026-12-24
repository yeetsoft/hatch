/* The paper's tint: an OKLCH chroma and an absolute hue. holiday.css carries the figures it derives.
   The cap lifts higher, and first light comes out of the crack. */
import { svgNode, type EggCostume } from '../egg';
import { clock, rocket, burst } from '../flowIcons';

const gold = { fill: 'var(--holiday-gold)' };
const light = { fill: 'var(--holiday-sun)' };

const egg: EggCostume = {
  capTransform: 'translate(-3 -11) rotate(-9 50 30)',
  under: [
    svgNode('circle', { cx: '50', cy: '47', r: '19' }, gold),
    svgNode('circle', { cx: '50', cy: '47', r: '12' }, light),
    svgNode(
      'path',
      { d: 'M26.8 37.6L13.8 32.4M32.6 29.0L22.9 18.9M67.4 29.0L77.1 18.9M73.2 37.6L86.2 32.4', fill: 'none', 'stroke-width': '4', 'stroke-linecap': 'round' },
      { stroke: 'var(--holiday-gold)' },
    ),
  ],
  over: [
    svgNode('path', { d: 'M88.00 -4.00L89.98 4.02L98.00 6.00L89.98 7.98L88.00 16.00L86.02 7.98L78.00 6.00L86.02 4.02Z' }, light),
    svgNode('path', { d: 'M99.00 24.00L100.19 28.81L105.00 30.00L100.19 31.19L99.00 36.00L97.81 31.19L93.00 30.00L97.81 28.81Z' }, gold),
    svgNode('path', { d: 'M6.00 7.50L7.29 12.71L12.50 14.00L7.29 15.29L6.00 20.50L4.71 15.29L-0.50 14.00L4.71 12.71Z' }, gold),
  ],
};

export default { id: 'new-years-day', paper: { tint: 0.006, hue: 60 }, egg, icons: { waiting: clock, inFlight: rocket, delivered: burst } };
