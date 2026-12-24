/* The flow icons: what a column head wears in place of its dot on a winter holiday. One colour, currentColor, so the
   column's own colour reaches it, in a 16 by 16 box. Drawn path for path from the design's sheet. */
import { svgNode, type SvgNode } from './egg';

const fill = (d: string): SvgNode => svgNode('path', { d, fill: 'currentColor' });

const stroke = (d: string, width = 1.3): SvgNode =>
  svgNode('path', {
    d,
    fill: 'none',
    stroke: 'currentColor',
    'stroke-width': String(width),
    'stroke-linecap': 'round',
    'stroke-linejoin': 'round',
  });

const dot = (cx: string, cy: string): SvgNode => svgNode('circle', { cx, cy, r: '.9', fill: 'currentColor' });

/** Santa's sack, tied at the neck: work packed and ready to go. */
export const sack: SvgNode[] = [
  fill('M5 6.7C3.2 8.3 2.2 10.6 2.5 12.4C2.8 14 4 14.8 5.7 14.8H10.3C12 14.8 13.2 14 13.5 12.4C13.8 10.6 12.8 8.3 11 6.7Z'),
  fill('M5.5 5.4L4.2 2.1C5.4 2.7 6.7 3 8 3C9.3 3 10.6 2.7 11.8 2.1L10.5 5.4Z'),
];

/** The sleigh, facing right: work in flight. */
export const sleigh: SvgNode[] = [
  fill('M2.4 3.6H4.2C4.3 6 5.6 7.4 7.9 7.4H9.6C10.5 7.4 11 6.9 11 6V4.6H13.6V7.4C13.6 9.6 12.1 10.9 9.9 10.9H7.2C4.3 10.9 2.4 9 2.4 6Z'),
  stroke('M2 13.7H10.9C12.6 13.7 13.8 12.8 14.1 11.2', 1.3),
  stroke('M5.2 10.9V13.7M9.6 10.9V13.7', 1.1),
];

/** A present: a lid, a box, a bow. The ribbon is the gap. Work delivered. */
export const present: SvgNode[] = [
  fill('M1.8 6.1C1.8 5.6 2.2 5.2 2.7 5.2H7.1V8H1.8Z'),
  fill('M8.9 5.2H13.3C13.8 5.2 14.2 5.6 14.2 6.1V8H8.9Z'),
  fill('M2.8 9H7.1V14.8H3.9C3.3 14.8 2.8 14.3 2.8 13.7Z'),
  fill('M8.9 9H13.2V13.7C13.2 14.3 12.7 14.8 12.1 14.8H8.9Z'),
  fill('M8 5.1C7.3 2.9 5.7 1.3 4.4 2C3.1 2.8 4 4.7 6 5.1Z'),
  fill('M8 5.1C8.7 2.9 10.3 1.3 11.6 2C12.9 2.8 12 4.7 10 5.1Z'),
];

/** A clock at five to midnight: waiting. */
export const clock: SvgNode[] = [
  svgNode('circle', { cx: '8', cy: '8.8', r: '5.5', fill: 'none', stroke: 'currentColor', 'stroke-width': '1.5' }),
  stroke('M8 8.8V6.2M8 8.8L6.1 5.6', 1.3),
  stroke('M6.4 1.6H9.6', 1.4),
];

/** A rocket on its stick, going up: in flight. Drawn upright about its own middle, then leant over. */
export const rocket: SvgNode[] = [
  svgNode('g', { transform: 'translate(9.4 6.6) rotate(45)' }, undefined, [
    fill('M0-6.6C1.6-5.2 2.5-3.6 2.5-1.9V2.4H-2.5V-1.9C-2.5-3.6-1.6-5.2 0-6.6Z'),
    fill('M-2.5 0.2L-4.9 3.6H-2.5Z'),
    fill('M2.5 0.2L4.9 3.6H2.5Z'),
    stroke('M0 3.4V9', 1.3),
  ]),
  stroke('M1.4 10.2L2.6 11.4M4.6 14.6L5.8 13.4', 1.1),
];

/** It went off: delivered. */
export const burst: SvgNode[] = [
  stroke('M8 5.4V2.6M8 10.6V13.4M5.4 8H2.6M10.6 8H13.4M6.2 6.2L4.3 4.3M9.8 9.8L11.7 11.7M6.2 9.8L4.3 11.7M9.8 6.2L11.7 4.3', 1.3),
  dot('8', '1'),
  dot('15', '8'),
  dot('8', '15'),
  dot('1', '8'),
];
