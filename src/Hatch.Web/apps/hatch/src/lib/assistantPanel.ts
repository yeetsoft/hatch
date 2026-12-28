/** Where the panel's own state is persisted - namespaced next to
    `hatch.timeline.hidden` (lib/timelineHidden.ts). */
export const ASSISTANT_PANEL_STORAGE_KEY = 'hatch.assistant.panel';

/** The router state flag the console's Ask the Assistant navigates to
    `/assistant` with in a window too narrow for the panel: its value is the
    issue's key, which the page offers to ask about (pages/AssistantPage.tsx).
    A flag in `location.state`, as lib/scope.ts's OPEN_QUEUE is. */
export const ASK_ABOUT = 'hatchAskAbout';

/** What the panel remembers across a reload or a change of page: whether it
    was open, which conversation it showed - null for a new one not yet
    started - and what was typed into each box and not sent, keyed by
    conversation id or `'new'` (pages/AssistantPage.tsx's own `NEW`) for the
    unsent box of a conversation that has not started. `subjectKey` is the
    issue a new conversation was opened for (the console's Ask the Assistant),
    which its empty box offers to ask about; null for none. */
export interface AssistantPanelState {
  open: boolean;
  conversationId: string | null;
  subjectKey: string | null;
  drafts: Record<string, string>;
}

const EMPTY: AssistantPanelState = { open: false, conversationId: null, subjectKey: null, drafts: {} };

function isDrafts(value: unknown): value is Record<string, string> {
  return typeof value === 'object' && value !== null
    && Object.values(value).every((v) => typeof v === 'string');
}

/** The stored state, or the empty one - try/catch for the same reason
    `readHidden` does one: localStorage throws in a partitioned or
    locked-down context, and the panel still has to render. */
export function readAssistantPanel(): AssistantPanelState {
  try {
    const stored: unknown = JSON.parse(window.localStorage.getItem(ASSISTANT_PANEL_STORAGE_KEY) ?? 'null');
    if (typeof stored === 'object' && stored !== null) {
      const { open, conversationId, subjectKey, drafts } = stored as Record<string, unknown>;
      return {
        open: typeof open === 'boolean' ? open : EMPTY.open,
        conversationId: typeof conversationId === 'string' ? conversationId : null,
        subjectKey: typeof subjectKey === 'string' ? subjectKey : null,
        drafts: isDrafts(drafts) ? drafts : {},
      };
    }
  } catch {
    /* See above. */
  }
  return EMPTY;
}

/** What a box should hold on coming to a conversation: `composer`, what is in
    memory, unless it is empty, else `panel`, what storage remembers. Memory
    starts empty, so anything in it is newer than storage (a refused message put
    back); empty means a reload. */
export function seedDraft(composer: string, panel: string): string {
  return composer !== '' ? composer : panel;
}

/** Persists the state. A store that cannot be written is not worth
    surfacing: the choice holds until the next reload, as the timeline's
    hidden rows do. */
export function writeAssistantPanel(state: AssistantPanelState): void {
  try {
    window.localStorage.setItem(ASSISTANT_PANEL_STORAGE_KEY, JSON.stringify(state));
  } catch {
    /* See above. */
  }
}
