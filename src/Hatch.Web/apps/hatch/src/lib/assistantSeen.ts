/**
 * How the Assistant page tells the bar that a reply has been seen.
 *
 * A window event, as `lib/localPerson.ts`: the page and the bar are mounted at
 * once and never unmount each other. Fired after the server has acknowledged
 * the mark, so a listener reads the count again rather than being handed one.
 */
export const ASSISTANT_SEEN = 'hatch:assistant-seen';

export const announceAssistantSeen = () => window.dispatchEvent(new Event(ASSISTANT_SEEN));
