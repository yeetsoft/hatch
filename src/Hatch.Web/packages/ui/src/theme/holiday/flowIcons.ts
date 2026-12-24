/* The flow icons: what a column head wears in place of its dot on a dressed holiday. One colour, currentColor, so the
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

const ring = (cx: string, cy: string, r: string): SvgNode => svgNode('circle', { cx, cy, r, fill: 'currentColor' });

/** A sparkler, lit: a stick, and sparks off its tip. Waiting for the Fourth. */
export const sparkler: SvgNode[] = [
  stroke('M2.4 14.2L8.4 8.2', 1.6),
  stroke('M10.6 5.4V1.8M10.6 5.4L13.4 2.9M10.6 5.4H14.4M10.6 5.4L13.2 8M10.6 5.4L7.9 2.9', 1.2),
  dot('15', '5.4'),
  dot('8', '1.2'),
];

/** A cauldron on three feet, with bubbles over its brim: work stirring. */
export const cauldron: SvgNode[] = [
  fill('M1.8 6.6C1.8 6.2 2.1 5.9 2.5 5.9H13.5C13.9 5.9 14.2 6.2 14.2 6.6V7.2H1.8Z'),
  fill('M2.5 8H13.5C13.5 11.4 11.3 13.5 8 13.5C4.7 13.5 2.5 11.4 2.5 8Z'),
  fill('M4.6 12.6L3.4 15H5.4L6.3 13.3Z'),
  fill('M11.4 12.6L12.6 15H10.6L9.7 13.3Z'),
  ring('5.4', '3.9', '1.3'),
  ring('9', '2.7', '1.1'),
  ring('11.6', '4.4', '.9'),
];

/** A broom, leant over, its ragged bristles to the lower right: work in flight. */
export const broomstick: SvgNode[] = [
  stroke('M1.4 2.2L8.8 8.3', 1.5),
  fill('M7.8 10.2L10.6 6.8L15.4 9.2L13.9 10.6L15 12.2L12.9 12.3L12.8 14.4L10.9 13.1L9.4 14.9L8.8 12.6Z'),
];

/** A wrapped sweet, twisted at both ends: delivered. */
export const sweet: SvgNode[] = [
  fill('M5.4 4.6C7 3.8 9 3.8 10.6 4.6C12.4 6 12.4 10 10.6 11.4C9 12.2 7 12.2 5.4 11.4C3.6 10 3.6 6 5.4 4.6Z'),
  fill('M4.6 8L0.8 4.8V11.2Z'),
  fill('M11.4 8L15.2 4.8V11.2Z'),
];

/** An acorn, cap and stem: waiting for the harvest. */
export const acorn: SvgNode[] = [
  fill('M2.8 7.2C2.8 4.6 5 3.2 8 3.2C11 3.2 13.2 4.6 13.2 7.2Z'),
  stroke('M8 3.2V1.2', 1.5),
  fill('M3.8 8.2H12.2C12.2 11.8 10.4 14.8 8 14.8C5.6 14.8 3.8 11.8 3.8 8.2Z'),
];

/** A leaf coming down, with the wind's curl behind it: in flight. */
export const fallingLeaf: SvgNode[] = [
  fill('M4.2 11.8C2.6 7.2 5.2 3 12.4 2.2C13.2 8.2 9.8 12.8 5.2 12.6Z'),
  stroke('M2.2 14.6L6.2 10.4', 1.3),
  stroke('M12.8 9.6C14.4 10.6 14.6 12.6 13.4 14', 1.2),
];

/** A pie in its tin, hot: a dome, a rim, steam. Delivered. */
export const pie: SvgNode[] = [
  fill('M2.6 8C2.6 6 5 4.8 8 4.8C11 4.8 13.4 6 13.4 8Z'),
  fill('M1.4 8.6H14.6C15 8.6 15.2 8.8 15.2 9.1C15.2 9.4 15 9.6 14.6 9.6H1.4C1 9.6.8 9.4.8 9.1C.8 8.8 1 8.6 1.4 8.6Z'),
  fill('M2.4 10.4H13.6L12.8 13.8C12.7 14.2 12.4 14.4 12 14.4H4C3.6 14.4 3.3 14.2 3.2 13.8Z'),
  stroke('M6 3.6C5.2 2.8 6.8 2.2 6 1.2M10 3.6C9.2 2.8 10.8 2.2 10 1.2', 1.1),
];
