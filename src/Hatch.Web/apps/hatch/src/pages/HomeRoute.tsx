import { useMe } from '../lib/useMe';
import { AmbitionsPage } from './AmbitionsPage';
import { BoardPage } from './BoardPage';
import { ReadinessPage } from './ReadinessPage';

/* What `/` and the unknown-route fallback both mount. Drawing nothing until
   the first Me read has settled keeps the board from flashing in ahead of
   a person whose home screen is Ambitions. */
export function HomeRoute() {
  const { me, settled } = useMe();
  if (!settled) return null;
  if (me?.home === 'ambitions') return <AmbitionsPage />;
  if (me?.home === 'readiness') return <ReadinessPage />;
  return <BoardPage />;
}
