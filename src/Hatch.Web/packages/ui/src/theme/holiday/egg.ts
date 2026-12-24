/* The egg in a holiday costume, as data: <HatchMark> draws it with React and
   standalone/topbar.ts with DOM calls, so this file knows neither. */
import { HATCH_MARK_BODY, HATCH_MARK_BOUNDS, HATCH_MARK_CAP } from '../../brand/hatchMark';

export interface SvgNode {
  tag: string;
  /** SVG attribute names, as written in markup. */
  attrs: Record<string, string>;
  /** CSS property names. Colours go here, so they can be tokens. */
  style?: Record<string, string>;
  children?: SvgNode[];
}

export interface EggCostume {
  /** Drawn behind the shell. */
  under?: SvgNode[];
  /** Drawn on top of it. A `clip-path` here may name `url(#egg)`, the shell, or `url(#hat)`, the party cone. */
  over: SvgNode[];
  /** Moves the cap, and the shell clip with it. */
  capTransform?: string;
  /** The shell's own two colours, top left to bottom right. A costume that has them keeps them in the tab icon too,
      where the shell would otherwise be the house blue. */
  shell?: readonly [string, string];
}

/** The party hat's cone, here because the clip and the costume both draw it. */
export const PARTY_CONE = 'M24 27L38-16L70 19Q48 33 24 27Z';

export function svgNode(tag: string, attrs: Record<string, string>, style?: Record<string, string>, children?: SvgNode[]): SvgNode {
  return { tag, attrs, style, children };
}

/** A clip reference in a costume, pointed at this egg's own clip so two eggs never share one. */
function scoped(node: SvgNode, uid: string): SvgNode {
  const clip = node.attrs['clip-path'];
  return {
    ...node,
    attrs: clip ? { ...node.attrs, 'clip-path': clip.replace('url(#', `url(#${uid}-`) } : node.attrs,
    children: node.children?.map((child) => scoped(child, uid)),
  };
}

/** Everything inside a costumed egg's <svg>, whose fill is `url(#uid)`: the cap and body name none, so they inherit it
    and the forced-colours rule on the <svg> still reaches them.
    The costume's own `shell` wins; else `gradient` paints the shell in literal colours instead of the costume's
   own egg tokens. */
export function costumeNodes(costume: EggCostume, uid: string, gradient?: readonly [string, string]): SvgNode[] {
  const { x1, y1, x2, y2 } = HATCH_MARK_BOUNDS;
  const cap = svgNode('path', { d: HATCH_MARK_CAP, ...(costume.capTransform ? { transform: costume.capTransform } : {}) });
  const body = svgNode('path', { d: HATCH_MARK_BODY });
  const stop = (offset: string, colour: string) => svgNode('stop', { offset }, { 'stop-color': colour });
  const [from, to] = costume.shell ?? gradient ?? ['var(--holiday-egg-from)', 'var(--holiday-egg-to)'];

  const defs = svgNode('defs', {}, undefined, [
    svgNode(
      'linearGradient',
      { id: uid, gradientUnits: 'userSpaceOnUse', x1: String(x1), y1: String(y1), x2: String(x2), y2: String(y2) },
      undefined,
      [stop('0', from), stop('1', to)],
    ),
    svgNode('clipPath', { id: `${uid}-egg` }, undefined, [cap, body]),
    svgNode('clipPath', { id: `${uid}-hat` }, undefined, [svgNode('path', { d: PARTY_CONE })]),
  ]);

  return [defs, ...(costume.under ?? []), cap, body, ...costume.over].map((node) => scoped(node, uid));
}
