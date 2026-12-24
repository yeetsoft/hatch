/* Veterans Day, a quiet look: a star on a ribbon. */
import { svgNode } from '../egg';
import { rimmed, star } from '../emblem';

const emblem = rimmed([
  svgNode('path', { d: 'M70 62H78L84 76L76 80Z' }, { fill: 'var(--holiday-poppy)' }),
  svgNode('path', { d: 'M90 62H82L76 76L84 80Z' }, { fill: 'var(--holiday-cobalt)' }),
  svgNode('path', { d: star(80, 87, 11) }, { fill: 'var(--holiday-straw)' }),
]);

export default { id: 'veterans-day', egg: { over: [] }, emblem };
