import { useRef, useState } from 'react';
import type { ShownTodo } from '../keep';
import { useFocusBack } from './useFocusBack';

/**
 * Filing a ticket from a todo, from its page or from Focus: the Hatch it sheet's state, as `useHandOff` holds
 * the hand-off sheet's. `todo` is the one on screen. The sheet lives with the screen, not in the todo's menu,
 * whose own sheet shuts when an action runs.
 */
export function useHatchIt({ todo, list }: { todo: ShownTodo | undefined; list: string }) {
  const [open, setOpen] = useState(false);
  // The control that opened the sheet, which gets the focus back when it shuts.
  const opener = useRef<HTMLElement | null>(null);
  useFocusBack(open, opener);

  return {
    /** Opens the sheet; `from` is the control pressed. */
    start(from?: HTMLElement | null) {
      opener.current = from ?? null;
      setOpen(true);
    },
    /** What `HatchItSheet` takes while it is open; null while it is shut, and for a todo that is not open. */
    sheet: open && todo && todo.state === 'open' ? { todo, list, onClose: () => setOpen(false) } : null,
  };
}
