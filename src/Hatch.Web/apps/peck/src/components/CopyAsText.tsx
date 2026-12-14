import { useEffect, useRef, useState } from 'react';
import { copyText } from '../lib/copyText';

/** How long "Copied" stays on the page. */
const COPIED_MS = 2000;

/**
 * "Copy as text": puts the text on the clipboard. It makes no call, so it works once the report has been read, with
 * no signal. Where the browser refuses the clipboard, the text is shown in a box, selected, to copy by hand. The
 * status region is always on the page, so a screen reader that has found it hears "Copied" when it fills. `what` names
 * the text for the box's label: `The report as text`, or `The brief as text` where the brief is what is copied.
 */
export function CopyAsText({ text, what = 'report' }: { text: string; what?: string }) {
  const [copied, setCopied] = useState(false);
  // The text the browser refused. The box shows only while it is still the text on the page, so a changed tick never leaves it stale.
  const [refused, setRefused] = useState<string | null>(null);
  const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  const box = useRef<HTMLTextAreaElement>(null);
  const boxShown = refused !== null && refused === text;

  useEffect(() => () => clearTimeout(timer.current), []);

  useEffect(() => {
    if (!boxShown) return;
    box.current?.focus();
    box.current?.select();
  }, [boxShown]);

  async function press() {
    clearTimeout(timer.current);
    setCopied(false);
    const ok = await copyText(text);
    if (!ok) {
      setRefused(text);
      return;
    }
    setRefused(null);
    setCopied(true);
    timer.current = setTimeout(() => setCopied(false), COPIED_MS);
  }

  return (
    <div className="peck-copy-block">
      <button type="button" className="peck-button peck-copy" onClick={() => void press()}>
        Copy as text
      </button>
      <p className="peck-copy-status" role="status">
        {copied ? 'Copied' : ''}
      </p>
      {boxShown && (
        <>
          <textarea ref={box} className="peck-copy-box" readOnly aria-label={`The ${what} as text`} value={text} />
          <p className="peck-client-panel-note">Your browser would not copy it. Copy the text above by hand.</p>
        </>
      )}
    </div>
  );
}
