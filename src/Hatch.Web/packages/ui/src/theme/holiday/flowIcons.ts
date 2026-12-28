/* The flow icons: what a column head wears in place of its dot on a full look's day. One colour, currentColor, so the
   column's own colour reaches it, in a 16 by 16 box. The winter four are drawn path for path from the design's sheet. */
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

/** A letter: its flap and the front, with the fold between them left as a gap. Waiting. */
export const envelope: SvgNode[] = [
  fill('M2.2 4C2.2 3.5 2.6 3.2 3.1 3.2H12.9C13.4 3.2 13.8 3.5 13.8 4L8 8.8Z'),
  fill('M2 5.3L8 10.3L14 5.3V12C14 12.5 13.6 12.9 13.1 12.9H2.9C2.4 12.9 2 12.5 2 12Z'),
];

/** An arrow going up and to the right, feathered at the tail: in flight. */
export const arrow: SvgNode[] = [
  stroke('M3 13L12 4', 1.4),
  fill('M14.2 1.8L9.2 3.2L12.8 6.8Z'),
  stroke('M3 13V9.8M3 13H6.2M5.4 10.6V8M5.4 10.6H8', 1.2),
];

/** A heart, whole: delivered. */
export const heart: SvgNode[] = [fill('M8 14.2C3.6 10.9 1.6 8.5 2.2 6C2.8 3.6 5.9 3 8 5.7C10.1 3 13.2 3.6 13.8 6C14.4 8.5 12.4 10.9 8 14.2Z')];

/** A three-leaf shamrock on its stem: waiting. */
export const shamrock: SvgNode[] = [
  ...[0, 120, 240].map((turn) =>
    svgNode('path', {
      d: 'M0 0C-.9-.7-1.2-1.2-.9-1.6C-.6-2-.1-1.8 0-1.3C.1-1.8 .6-2 .9-1.6C1.2-1.2 .9-.7 0 0Z',
      transform: `translate(8 8) rotate(${turn}) scale(2.5)`,
      fill: 'currentColor',
    }),
  ),
  stroke('M8 8.4C8.2 11 9 12.8 10.8 14', 1.3),
];

/** A rainbow of three bands, coming down to the ground: in flight. */
export const rainbow: SvgNode[] = [
  stroke('M1.6 12.4A6.4 6.4 0 0 1 14.4 12.4', 1.5),
  stroke('M4 12.4A4 4 0 0 1 12 12.4', 1.5),
  stroke('M6.4 12.4A1.6 1.6 0 0 1 9.6 12.4', 1.5),
];

/** A pot with gold heaped over its rim: delivered. */
export const pot: SvgNode[] = [
  svgNode('circle', { cx: '5.8', cy: '4.6', r: '1.4', fill: 'currentColor' }),
  svgNode('circle', { cx: '8.2', cy: '3.7', r: '1.4', fill: 'currentColor' }),
  svgNode('circle', { cx: '10.6', cy: '4.6', r: '1.4', fill: 'currentColor' }),
  fill('M2.4 7.4C2.4 6.7 2.9 6.2 3.6 6.2H12.4C13.1 6.2 13.6 6.7 13.6 7.4C13.6 8.1 13.1 8.5 12.4 8.5H3.6C2.9 8.5 2.4 8.1 2.4 7.4Z'),
  fill('M3.4 9.4H12.6C13.4 10 14 11 14 12C14 13.8 11.6 14.8 8 14.8C4.4 14.8 2 13.8 2 12C2 11 2.6 10 3.4 9.4Z'),
];

/** An Easter basket by its handle: waiting. */
export const basket: SvgNode[] = [
  stroke('M4.6 7.4C4.6 2.8 11.4 2.8 11.4 7.4', 1.4),
  fill('M1.8 7.8C1.8 7.4 2.1 7.2 2.5 7.2H13.5C13.9 7.2 14.2 7.4 14.2 7.8V9H1.8Z'),
  fill('M2.2 10H13.8L12.8 13.6C12.6 14.3 12.1 14.7 11.4 14.7H4.6C3.9 14.7 3.4 14.3 3.2 13.6Z'),
];

/** A rabbit in mid-hop, facing right: in flight. */
export const rabbit: SvgNode[] = [
  fill('M9.8 6.2C9.1 3.8 9.3 1.6 10.3 1.3C11.3 1.1 11.9 3.2 11.8 6Z'),
  fill('M12.3 6.2C12.2 3.8 13 2.2 13.9 2.4C14.8 2.7 14.6 5 13.4 6.9Z'),
  svgNode('circle', { cx: '11.8', cy: '8.2', r: '2.5', fill: 'currentColor' }),
  fill('M2.6 12.6C2.6 10.2 4.8 9 7.4 9C9.6 9 11 10.2 11 11.8V12.8C11 13.5 10.5 14 9.8 14H4.2C3.3 14 2.6 13.5 2.6 12.6Z'),
  svgNode('circle', { cx: '2.2', cy: '11.4', r: '1.3', fill: 'currentColor' }),
];

/** A chick looking out of the cracked shell: delivered. The eye is a hole in its head. */
export const chick: SvgNode[] = [
  svgNode('path', {
    d: 'M4.6 5A3 3 0 1 1 10.6 5A3 3 0 1 1 4.6 5ZM8 4.4A.75 .75 0 1 0 9.5 4.4A.75 .75 0 1 0 8 4.4Z',
    fill: 'currentColor',
    'fill-rule': 'evenodd',
  }),
  fill('M11.2 4.2L13.8 5.1L11.2 6Z'),
  stroke('M7.2 2V.9', 1.1),
  fill('M2.4 11.2L4.4 9.4L6.2 11.4L8 9.4L9.8 11.4L11.6 9.4L13.6 11.2C13.4 13.4 11.4 14.9 8 14.9C4.6 14.9 2.6 13.4 2.4 11.2Z'),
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
