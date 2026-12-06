import { useRef, useState } from 'react';
import { keep } from '../keep';
import type { ClashField } from '../keep/changes';
import { FIELD_NAMES } from '../lib/clashWords';
import { useFocusBack } from '../lib/useFocusBack';
import { ClashSheet } from './ClashSheet';
import { Mark } from './TodoMark';
import { Sheet } from './Sheet';

/**
 * Says in words that somebody else changed this field too, and a tap opens the
 * clash screen for it alone. Nothing where no clash is waiting for it; the other
 * fields go on working beside it. `names` are what the todo goes by.
 */
export function NeedsYou({ field, needsYou, names }: { field: ClashField; needsYou: ReadonlySet<ClashField>; names: readonly string[] }) {
  const [open, setOpen] = useState(false);
  const opener = useRef<HTMLButtonElement>(null);
  useFocusBack(open, opener);

  if (!needsYou.has(field) && !open) return null;

  return (
    <>
      {needsYou.has(field) && (
        <button
          ref={opener}
          type="button"
          className="peck-todo-mark-open peck-needs-you"
          aria-haspopup="dialog"
          aria-label={`Needs you: ${FIELD_NAMES[field]}. Open`}
          onClick={() => setOpen(true)}
        >
          <Mark form="needs-you" />
        </button>
      )}
      {open && (
        <Sheet
          title="Needs you"
          onClose={() => {
            // A choice still inside its five seconds is not made: closing asks again.
            keep.forgetDecision();
            // Answering the last clash takes this button away; the focus goes to the field it was about, not to the top of the page.
            const home = opener.current?.closest('section, .peck-todo-title');
            setOpen(false);
            requestAnimationFrame(() => {
              if (!opener.current?.isConnected) home?.querySelector<HTMLElement>('button:not(.peck-needs-you), textarea, input:not([tabindex="-1"])')?.focus();
            });
          }}
        >
          <ClashSheet todo={names} field={field} />
        </Sheet>
      )}
    </>
  );
}
