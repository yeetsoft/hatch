/* Juneteenth, a quiet look: the star and its burst. */
import { svgNode } from '../egg';
import { rimmed, star } from '../emblem';

const emblem = rimmed([
  svgNode('path', { d: star(80, 80, 18, 13, 12), 'stroke-width': '2.6' }, { fill: 'none', stroke: 'var(--holiday-white)' }),
  svgNode('path', { d: star(80, 80, 9) }, { fill: 'var(--holiday-white)' }),
]);

export default { id: 'juneteenth', egg: { over: [] }, emblem };
