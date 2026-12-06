import { useRef, useState } from 'react';
import { useFocusBack } from '../lib/useFocusBack';
import { NewListSheet } from './NewListSheet';

/** "New list", for the screen of a person in no list yet: a button that opens the form that makes one. */
export function NewListButton() {
  const [open, setOpen] = useState(false);
  const button = useRef<HTMLButtonElement>(null);
  useFocusBack(open, button);

  return (
    <>
      <button ref={button} type="button" className="peck-button" aria-haspopup="dialog" onClick={() => setOpen(true)}>
        New list
      </button>
      {open && <NewListSheet onClose={() => setOpen(false)} />}
    </>
  );
}
