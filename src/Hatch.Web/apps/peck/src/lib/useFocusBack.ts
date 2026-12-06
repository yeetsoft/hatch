import { useEffect, useRef, type RefObject } from 'react';

/**
 * Gives the focus back to what opened a sheet, once the sheet is gone. Escape
 * does it by itself; Close, a tap outside and a button that takes the dialog
 * away do not, so it is done here, as `AvatarButton` does.
 */
export function useFocusBack(open: boolean, opener: RefObject<HTMLElement | null>): void {
  const wasOpen = useRef(false);
  useEffect(() => {
    if (wasOpen.current && !open) opener.current?.focus();
    wasOpen.current = open;
  }, [open, opener]);
}
