/* Columbus Day / Indigenous Peoples' Day, a quiet look: a leaf. */
import { svgNode } from '../egg';
import { rimmed } from '../emblem';

const emblem = rimmed([
  svgNode('path', { d: 'M64 96C62 80 70 66 96 64C96 86 84 96 70 94L66 98Z' }, { fill: 'var(--holiday-leaf)' }),
  svgNode('path', { d: 'M68 94L90 70', 'stroke-width': '2.4', 'stroke-linecap': 'round' }, { fill: 'none', stroke: 'var(--holiday-bark)' }),
]);

export default { id: 'second-monday-of-october', egg: { over: [] }, emblem };
