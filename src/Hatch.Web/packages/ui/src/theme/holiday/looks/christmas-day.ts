/* The paper's tint: an OKLCH chroma and an absolute hue. holiday.css carries the figures it derives.
   The egg is tied with a ribbon, a bow on top. */
import { svgNode, type EggCostume } from '../egg';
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

export default { id: 'christmas-day', paper: { tint: 0.006, hue: 85 }, egg, icons: { waiting: sack, inFlight: sleigh, delivered: present } };
