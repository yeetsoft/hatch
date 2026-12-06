import { useEffect, useRef, useState } from 'react';
import { Avatar } from './Avatar';
import { SignOutSheet } from './SignOutSheet';

/** The person's avatar in the masthead, as the way into the sheet that signs out. */
export function AvatarButton({ name }: { name: string }) {
  const [open, setOpen] = useState(false);
  const button = useRef<HTMLButtonElement>(null);
  const wasOpen = useRef(false);

  // Escape hands the focus back by itself. Close, a tap outside and Stay signed
  // in take the dialog away instead, so it is given back here, once it is gone.
  useEffect(() => {
    if (wasOpen.current && !open) button.current?.focus();
    wasOpen.current = open;
  }, [open]);

  return (
    <>
      <button
        ref={button}
        type="button"
        className="peck-avatar-button"
        aria-label={`Signed in as ${name}`}
        aria-haspopup="dialog"
        onClick={() => setOpen(true)}
      >
        <Avatar name={name} />
      </button>
      {open && <SignOutSheet name={name} onClose={() => setOpen(false)} />}
    </>
  );
}
