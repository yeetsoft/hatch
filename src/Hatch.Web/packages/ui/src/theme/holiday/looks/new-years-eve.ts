/* The paper's tint: an OKLCH chroma and an absolute hue. holiday.css carries the figures it derives.
   The egg wears a party hat, a little crooked, with confetti. */
import { PARTY_CONE, svgNode, type EggCostume } from '../egg';
import { clock, rocket, burst } from '../flowIcons';

const gold = { fill: 'var(--holiday-gold)' };
const rose = { fill: 'var(--holiday-rose)' };
const ice = { fill: 'var(--holiday-ice)' };

const egg: EggCostume = {
  over: [
    svgNode('path', { d: PARTY_CONE }, gold),
    svgNode('g', { 'clip-path': 'url(#hat)' }, { fill: 'var(--holiday-pink)' }, [
      svgNode('path', { d: 'M20 12L60-8L62-2L22 18Z' }),
      svgNode('path', { d: 'M20 26L74 0L76 6L22 32Z' }),
      svgNode('path', { d: 'M30-2L50-14L52-8L32 4Z' }),
    ]),
    svgNode('path', { d: 'M24 27Q48 33 70 19', fill: 'none', 'stroke-width': '5', 'stroke-linecap': 'round' }, { stroke: 'var(--holiday-ice)' }),
    svgNode('circle', { cx: '38', cy: '-16', r: '6.5' }, ice),
    svgNode('rect', { x: '78', y: '-4', width: '6', height: '6', rx: '1', transform: 'rotate(20 81 -1)' }, gold),
    svgNode('circle', { cx: '91', cy: '14', r: '3.4' }, rose),
    svgNode('rect', { x: '86', y: '30', width: '5', height: '5', rx: '1', transform: 'rotate(-25 88 32)' }, ice),
    svgNode('circle', { cx: '9', cy: '14', r: '3' }, ice),
    svgNode('rect', { x: '4', y: '30', width: '5', height: '5', rx: '1', transform: 'rotate(30 6 32)' }, rose),
    svgNode('path', { d: 'M74 8Q80 12 77 18', fill: 'none', 'stroke-width': '2.6', 'stroke-linecap': 'round' }, { stroke: 'var(--holiday-rose)' }),
  ],
};

export default { id: 'new-years-eve', paper: { tint: 0.005, hue: 305 }, egg, icons: { waiting: clock, inFlight: rocket, delivered: burst } };
