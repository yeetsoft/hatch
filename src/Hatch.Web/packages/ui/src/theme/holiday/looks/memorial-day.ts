/* Memorial Day, a quiet look: a red poppy. */
import { svgNode } from '../egg';
import { rimmed } from '../emblem';

const petal = (cx: string, cy: string, token: string) => svgNode('circle', { cx, cy, r: '10' }, { fill: `var(${token})` });

const emblem = rimmed([
  petal('72', '74', '--holiday-poppy'),
  petal('88', '74', '--holiday-poppy'),
  petal('72', '88', '--holiday-poppy-deep'),
  petal('88', '88', '--holiday-poppy-deep'),
  svgNode('circle', { cx: '80', cy: '81', r: '5.5' }, { fill: 'var(--holiday-coal)' }),
]);

export default { id: 'memorial-day', egg: { over: [] }, emblem };
