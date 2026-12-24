/* The bar's ornament as data: a picture for the bar's free space, and a faint texture that may run under the
   whole bar. <TopBar> draws it with React and standalone/topbar.ts with DOM calls, so this file knows neither.
   Where each part shows is TopBar.css's and holiday.css's. */
import { svgNode, type SvgNode } from './egg';

export interface HolidayOrnament {
  /** The picture's width; it is as tall as the bar. holiday.css shows it at this plus 16. */
  width: number;
  picture: SvgNode[];
  /** One tile, repeated along the bar's lower edge. */
  texture?: { tile: [number, number]; nodes: SvgNode[] };
}

const HEIGHT = '48';

/** Every id, and every reference to one, made this bar's own, so two bars share no pattern or gradient. */
function scoped(node: SvgNode, uid: string): SvgNode {
  const own = (record: Record<string, string>) =>
    Object.fromEntries(
      Object.entries(record).map(([name, value]) => [name, name === 'id' ? `${uid}-${value}` : value.replace('url(#', `url(#${uid}-`)]),
    );
  return {
    tag: node.tag,
    attrs: own(node.attrs),
    style: node.style && own(node.style),
    children: node.children?.map((child) => scoped(child, uid)),
  };
}

/** The two <svg>s of a look's ornament, for one bar. */
export function ornamentNodes(ornament: HolidayOrnament, uid: string): { texture?: SvgNode; picture: SvgNode } {
  const { width, picture, texture } = ornament;

  const tiled =
    texture &&
    svgNode('svg', { class: 'hatch-topbar__texture', width: '100%', height: HEIGHT, focusable: 'false' }, undefined, [
      svgNode('defs', {}, undefined, [
        svgNode(
          'pattern',
          { id: 'tile', patternUnits: 'userSpaceOnUse', width: String(texture.tile[0]), height: String(texture.tile[1]) },
          undefined,
          texture.nodes,
        ),
      ]),
      svgNode('rect', { width: '100%', height: HEIGHT, fill: 'url(#tile)' }),
    ]);

  const drawn = svgNode(
    'svg',
    { class: 'hatch-topbar__picture', width: String(width), height: HEIGHT, viewBox: `0 0 ${width} ${HEIGHT}`, focusable: 'false' },
    undefined,
    picture,
  );

  return { texture: tiled && scoped(tiled, uid), picture: scoped(drawn, uid) };
}
