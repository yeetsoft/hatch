/* Presidents' Day, a quiet look: one star. */
import { svgNode } from '../egg';
import { rimmed, star } from '../emblem';

const emblem = rimmed([svgNode('path', { d: star(80, 80, 17) }, { fill: 'var(--holiday-straw)' })]);

export default { id: 'presidents-day', egg: { over: [] }, emblem };
