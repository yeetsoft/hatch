import { useState } from 'react';

/**
 * A text the person is typing, which starts as `value` and starts again when
 * `value` changes under it - another person's change, or its own save landing.
 * It does not start again for a re-render with the same value, so typing is
 * never lost to the page redrawing.
 */
export function useDraft(value: string): [string, (text: string) => void] {
  const [draft, setDraft] = useState(value);
  const [seen, setSeen] = useState(value);
  if (seen !== value) {
    setSeen(value);
    setDraft(value);
  }
  return [draft, setDraft];
}
