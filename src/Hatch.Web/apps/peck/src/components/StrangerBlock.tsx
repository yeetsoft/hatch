import { useState } from 'react';
import type { Stranger } from '../keep';
import { strangerWords, type Chose } from '../lib/chooseForStranger';

/**
 * Another person signed in to a phone holding somebody else's lists. Peck shows
 * and sends none of them, and asks what to do: clear them and carry on, or sign
 * out so the first person can sign in. Either takes the phone's contents with
 * it or leaves them whole, so both say so.
 */
export function StrangerBlock({ stranger, onClear, onSignOut }: { stranger: Stranger; onClear: () => Promise<Chose>; onSignOut: () => Promise<Chose> }) {
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState(false);
  const words = strangerWords(stranger);

  const choose = (run: () => Promise<Chose>) => async () => {
    setBusy(true);
    setFailed(false);
    if ((await run()) === 'failed') {
      setBusy(false);
      setFailed(true);
    }
  };

  return (
    <section className="peck-stranger">
      <h2 className="peck-headline">{words.title}</h2>
      {words.lines.map((line) => (
        <p key={line}>{line}</p>
      ))}
      <p className="peck-muted">Clearing them deletes those lists, and any changes never sent, from this phone for good.</p>
      {failed && <p role="alert">That did not work. Try again.</p>}
      <div className="peck-sheet-actions">
        <button type="button" className="peck-button" disabled={busy} onClick={choose(onClear)}>
          {words.clear}
        </button>
        <button type="button" className="peck-button peck-button--quiet" disabled={busy} onClick={choose(onSignOut)}>
          {words.signOut}
        </button>
      </div>
    </section>
  );
}
