import { useState } from 'react';

/** A write in flight and what the server said against it. A refusal is shown where the form is and leaves every
    field as typed; a write that goes through reads the page again before anything is closed. */
export function useWrite(onWritten: () => Promise<void>) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function run(write: () => Promise<string | null>) {
    setBusy(true);
    setError(null);
    try {
      const refusal = await write();
      if (refusal !== null) {
        setError(refusal);
        return;
      }
      await onWritten();
    } finally {
      setBusy(false);
    }
  }

  return { busy, error, run };
}
