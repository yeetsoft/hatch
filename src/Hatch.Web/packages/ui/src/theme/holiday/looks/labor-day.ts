/* Labor Day, a quiet look: a wrench at rest, its open jaw up and to the right. */
import { svgNode } from '../egg';
import { rimmed } from '../emblem';

/* One jaw, a thick handle and a deep notch: what is left to read at nine pixels. */
const emblem = rimmed([
  svgNode('path', { d: 'M91 61C84 59 76 63 74 70C73 73 73 76 74 79L60 93C57 96 57 100 60 102C63 105 67 105 70 102L84 88C87 89 91 89 94 87C100 84 103 77 101 71L92 80L84 78L82 70Z' }, { fill: 'var(--holiday-straw)' }),
]);

export default { id: 'labor-day', egg: { over: [] }, emblem };
