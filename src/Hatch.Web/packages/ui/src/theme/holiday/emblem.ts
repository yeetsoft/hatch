/* The small emblem a quiet look sets beside the egg, as data like the costumes in ./egg.ts. Drawn in the egg's
   100 by 100 box, at its lower right. */
import { svgNode, type SvgNode } from './egg';

/** A star with `points` points, as a path, centred on (cx, cy), its first point up. */
export function star(cx: number, cy: number, outer: number, inner = outer * 0.42, points = 5): string {
  const corners: string[] = [];
  for (let i = 0; i < points * 2; i += 1) {
    const r = i % 2 === 0 ? outer : inner;
    const a = ((-90 + (i * 180) / points) * Math.PI) / 180;
    corners.push(`${(cx + r * Math.cos(a)).toFixed(2)} ${(cy + r * Math.sin(a)).toFixed(2)}`);
  }
  return `M${corners.join('L')}Z`;
}

/** The rim stands half of this past a shape, on each side. */
const RIM = 7;

/** `node` as the rim draws it: stroked in the bar's colour. A shape that is only a line keeps its own width inside
    the rim, so the rim still shows on both sides of it. */
function rim(node: SvgNode): SvgNode {
  const line = node.style?.stroke === undefined ? 0 : Number(node.attrs['stroke-width']);
  return {
    ...node,
    attrs: { ...node.attrs, 'stroke-width': String(line + RIM), 'stroke-linejoin': 'round', 'stroke-linecap': 'round' },
    style: { ...node.style, stroke: 'var(--chrome)' },
  };
}

/** The shapes twice over: with a rim in the bar's own colour, so they read against the shell, then plain. */
export function rimmed(shapes: SvgNode[]): SvgNode[] {
  const clear = { transform: 'translate(7 5)' };
  return [svgNode('g', clear, undefined, shapes.map(rim)), svgNode('g', clear, undefined, shapes)];
}
