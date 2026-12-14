import { createContext } from 'react';

/** How a paste, which the editor uploads itself, tells the control a file is on its way: `NoteBox` wraps the upload in
    this, so **Save** waits for a pasted picture as it does for one attached. Null outside a control. */
export const TrackUpload = createContext<(<T>(work: Promise<T>) => Promise<T>) | null>(null);
