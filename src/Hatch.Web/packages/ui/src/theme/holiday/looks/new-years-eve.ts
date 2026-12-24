/* The paper's tint: an OKLCH chroma and an absolute hue. holiday.css carries the figures it derives.
   The egg wears a party hat, a little crooked, with confetti. On the bar three fireworks are open, over more
   confetti. */
import { PARTY_CONE, svgNode, type EggCostume } from '../egg';
import type { HolidayOrnament } from '../ornament';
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

/** A firework already open: `rays` spokes, and a dot between each pair. */
function firework(cx: number, cy: number, r: number, colour: string, rays: number) {
  const at = (a: number, out: number) => [(cx + out * Math.cos(a)).toFixed(1), (cy + out * Math.sin(a)).toFixed(1)];
  const angle = (i: number) => (i * 2 * Math.PI) / rays;
  const d = Array.from({ length: rays }, (_, i) => `M${at(angle(i), r * 0.34).join(' ')}L${at(angle(i), r).join(' ')}`).join('');
  const dots = Array.from({ length: rays }, (_, i) => {
    const [x, y] = at(angle(i) + Math.PI / rays, r * 0.86);
    return svgNode('circle', { cx: x, cy: y, r: '.9' }, { fill: colour });
  });
  return svgNode('g', {}, undefined, [
    svgNode('path', { d, fill: 'none', 'stroke-width': '1.3', 'stroke-linecap': 'round' }, { stroke: colour }),
    ...dots,
  ]);
}

/** Confetti, x, y and colour, in a 360 wide tile. */
const bits = (
  [
    [20, 10, gold], [58, 36, rose], [96, 12, ice], [140, 38, gold], [182, 16, rose], [226, 34, ice],
    [268, 9, gold], [310, 30, rose], [344, 14, ice],
  ] as const
).map(([x, y, colour], i) =>
  svgNode(
    'rect',
    { x: String(x), y: String(y), width: '2.6', height: '2.6', rx: '.5', opacity: '.7', transform: `rotate(${i * 37} ${x + 1.3} ${y + 1.3})` },
    colour,
  ),
);

const ornament: HolidayOrnament = {
  width: 190,
  picture: [
    firework(44, 24, 19, 'var(--holiday-champagne)', 12),
    firework(104, 17, 13, 'var(--holiday-rose)', 10),
    firework(152, 28, 16, 'var(--holiday-ice)', 12),
  ],
  texture: { tile: [360, 48], nodes: bits },
};

export default { id: 'new-years-eve', paper: { tint: 0.005, hue: 305 }, egg, ornament, icons: { waiting: clock, inFlight: rocket, delivered: burst } };
