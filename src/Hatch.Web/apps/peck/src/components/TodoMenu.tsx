import { useRef, useState, type RefObject } from 'react';
import type { TodoAction } from '../lib/useTodoActions';
import { useFocusBack } from '../lib/useFocusBack';
import { Sheet } from './Sheet';

export { COPIED_MS, NO_LINK_WORDS } from '../lib/useTodoActions';

const whyId = (action: TodoAction) => `peck-todo-menu-why-${action.id}`;

/**
 * What the sheet holds: each of the todo's actions as a choice, off with its
 * reason beside it where it has one. Pure, so the choices can be read without
 * opening the sheet. `onChosen` runs after an action that does not keep the
 * sheet open. `opener` is the button that opened the sheet: an action that opens
 * a sheet of its own is given it to hand the focus back to, since this sheet's
 * own choice is gone by then.
 */
export function TodoMenuChoices({ actions, onChosen, opener }: { actions: readonly TodoAction[]; onChosen: () => void; opener?: RefObject<HTMLElement | null> }) {
  const off = actions.filter((action) => action.disabledWhy !== undefined);
  const said = actions.find((action) => action.announce !== undefined)?.announce ?? '';
  return (
    <>
      <div className="peck-sheet-actions peck-todo-menu">
        {actions.map((action) => (
          <button
            key={action.id}
            type="button"
            className="peck-sheet-choice"
            disabled={action.disabledWhy !== undefined}
            aria-describedby={action.disabledWhy !== undefined ? whyId(action) : undefined}
            onClick={() => {
              action.run(opener?.current);
              if (!action.keepsOpen) onChosen();
            }}
          >
            {action.label}
          </button>
        ))}
      </div>
      {off.map((action) => (
        <p key={action.id} id={whyId(action)} className="peck-todo-menu-why">
          {action.disabledWhy}
        </p>
      ))}
      <p className="peck-sr-only" role="status">
        {said}
      </p>
    </>
  );
}

/**
 * The page's menu: a button in the top bar, labelled More, that opens a sheet
 * of what can be done to this todo as a whole - the one list of its actions.
 * Choosing one shuts the sheet and does it, unless it keeps the sheet open to
 * say something back, as Copy link does with **Copied**. Focus goes back to
 * the button when the sheet shuts, however it shuts.
 */
export function TodoMenu({ actions }: { actions: readonly TodoAction[] }) {
  const [open, setOpen] = useState(false);
  const button = useRef<HTMLButtonElement>(null);
  useFocusBack(open, button);

  return (
    <>
      <button ref={button} type="button" className="peck-todo-more" aria-label="More" aria-haspopup="dialog" aria-expanded={open} onClick={() => setOpen(true)}>
        <svg width="20" height="20" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
          <circle cx="4" cy="10" r="1.75" fill="currentColor" />
          <circle cx="10" cy="10" r="1.75" fill="currentColor" />
          <circle cx="16" cy="10" r="1.75" fill="currentColor" />
        </svg>
      </button>
      {open && (
        <Sheet title="This todo" onClose={() => setOpen(false)}>
          <TodoMenuChoices actions={actions} onChosen={() => setOpen(false)} opener={button} />
        </Sheet>
      )}
    </>
  );
}
