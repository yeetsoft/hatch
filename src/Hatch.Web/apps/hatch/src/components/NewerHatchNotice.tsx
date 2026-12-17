import { useSyncExternalStore } from 'react';
import { Button } from '@hatch/ui';
import { newerHatchOffered, subscribeNewerHatch } from '../lib/deployReload';

/** Shown when the page could not load a file because Hatch was redeployed and
    the person holds text that a reload would lose. The reload is theirs to take. */
export function NewerHatchNotice() {
  const offered = useSyncExternalStore(subscribeNewerHatch, newerHatchOffered, () => false);
  if (!offered) return null;
  return (
    <div role="status" className="hatch-newer-hatch-notice">
      <span>A newer Hatch is running. Reload to use it; what you have typed is not saved yet.</span>
      <Button onClick={() => window.location.reload()}>Reload</Button>
    </div>
  );
}
