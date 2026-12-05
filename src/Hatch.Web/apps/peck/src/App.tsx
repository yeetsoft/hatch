import { useEffect, useState } from 'react';
// The subpath, never the `@hatch/ui` barrel: that one brings the board's
// component styles with it.
import { signInHref } from '@hatch/ui/signIn';
import { readMe, type PeckMe } from './lib/me';

export function App() {
  const [me, setMe] = useState<PeckMe>({ kind: 'loading' });

  useEffect(() => {
    let live = true;
    void readMe().then((answer) => {
      if (live) setMe(answer);
    });
    return () => {
      live = false;
    };
  }, []);

  return (
    <main>
      <h1>Peck</h1>
      {me.kind === 'named' && <p className="peck-name">{me.name}</p>}
      {me.kind === 'signed-out' && (
        <p>
          <a href={signInHref()}>Sign in</a>
        </p>
      )}
      {me.kind === 'error' && (
        <>
          <p role="alert">Couldn't reach Hatch.</p>
          <button type="button" onClick={() => location.reload()}>
            Reload
          </button>
        </>
      )}
    </main>
  );
}
