/* Martin Luther King Jr. Day, a quiet look: a dove in flight, head to the right. */
import { svgNode } from '../egg';
import { rimmed } from '../emblem';

/* One raised wing, a round head and a forked tail, so the outline alone says bird at nine pixels. */
const emblem = rimmed([
  svgNode('path', { d: 'M104 74L96 72C94 66 85 66 83 73C80 77 76 78 73 77L60 54C54 66 56 79 66 86L50 90L56 94L52 101L70 96C84 99 96 90 96 79Z' }, { fill: 'var(--holiday-white)' }),
]);

export default { id: 'mlk-day', egg: { over: [] }, emblem };
