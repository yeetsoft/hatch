import { Suspense } from 'react';
import { useMe } from '../lib/useMe';
import { AmbitionsPage, ReadinessPage } from '../lazyPages';
import { BoardPage } from './BoardPage';

/* What `/` and the unknown-route fallback both mount. Drawing nothing until
   the first Me read has settled keeps the board from flashing in ahead of
   a person whose home screen is Ambitions. */
export function HomeRoute() {
  const { me, settled } = useMe();
  if (!settled) return null;
  if (me?.home === 'ambitions') {
    return (
      <Suspense fallback={null}>
        <AmbitionsPage />
      </Suspense>
    );
  }
  if (me?.home === 'readiness') {
    return (
      <Suspense fallback={null}>
        <ReadinessPage />
      </Suspense>
    );
  }
  return <BoardPage />;
}
