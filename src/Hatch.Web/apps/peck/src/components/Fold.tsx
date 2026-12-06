import { useId, useState, type ReactNode } from 'react';

/** Where a fold keeps whether it is open: this phone's own storage, one key for each list and fold. */
const foldKey = (list: string, name: string): string => `peck.fold.${list}.${name}`;

/** A read or a write that fails - storage turned off, full, or not there - reads as shut, and says nothing. */
function wasOpen(key: string): boolean {
  try {
    return globalThis.localStorage?.getItem(key) === 'open';
  } catch {
    return false;
  }
}

function remember(key: string, open: boolean) {
  try {
    globalThis.localStorage?.setItem(key, open ? 'open' : 'shut');
  } catch {
    // Not kept: it opens shut next time, which is where it began.
  }
}

/**
 * A heading that is a button, over a body it shows and hides. It says whether
 * it is open (`aria-expanded`), shows its count shut or open, and stays as the
 * person left it on this phone. The body stays in the page when shut, `hidden`,
 * so the button can name it. It holds no todo of its own, so signing out leaves
 * what it remembers. `name` tells one fold of a list from another.
 */
export function Fold({ list, name, label, count, children }: { list: string; name: string; label: string; count: number; children: ReactNode }) {
  const bodyId = useId();
  const key = foldKey(list, name);
  const [open, setOpen] = useState(() => wasOpen(key));

  const toggle = () => {
    remember(key, !open);
    setOpen(!open);
  };

  return (
    <section className="peck-fold">
      <h2 className="peck-fold-head">
        <button type="button" className="peck-fold-button" aria-expanded={open} aria-controls={bodyId} onClick={toggle}>
          <span className="peck-fold-chevron" aria-hidden="true">
            {open ? '▾' : '▸'}
          </span>
          <span className="peck-fold-label">{label}</span>
          <span className="peck-count">{count}</span>
        </button>
      </h2>
      <div id={bodyId} className="peck-fold-body" hidden={!open}>
        {children}
      </div>
    </section>
  );
}
