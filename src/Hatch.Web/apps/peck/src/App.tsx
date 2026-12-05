import { useEffect, useState } from 'react';
// The subpath, never the `@hatch/ui` barrel: that one brings the board's
// component styles with it.
import { signInHref } from '@hatch/ui/signIn';
import { Avatar } from './components/Avatar';
import { PeckMark } from './components/PeckMark';
import { StatusStrip } from './components/StatusStrip';
import { readMe, type PeckMe } from './keep';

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
    <>
      <header className="peck-masthead">
        <PeckMark className="peck-mark" size={28} />
        <h1>Peck</h1>
        {me.kind === 'named' && <Avatar name={me.name} />}
      </header>
      <StatusStrip />
      <main className="peck-page">
        {me.kind === 'signed-out' && (
          <p>
            <a href={signInHref()}>Sign in</a>
          </p>
        )}
        {me.kind === 'error' && (
          <>
            <p role="alert">Couldn't reach Hatch.</p>
            <button type="button" className="peck-button" onClick={() => location.reload()}>
              Reload
            </button>
          </>
        )}
        {me.kind === 'named' && (
          <>
            <h2 className="peck-headline">This Hatch has Peck.</h2>
            <p className="peck-label">Your lists</p>
            <section className="peck-card">
              <p>Nothing is here yet.</p>
              <p className="peck-muted">Lists and todos will show up here as Peck grows.</p>
            </section>
            <a className="peck-button" href="/docs/peck">
              See what's next for Peck
            </a>
          </>
        )}
      </main>
    </>
  );
}
