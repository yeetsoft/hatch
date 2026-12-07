/** What a todo with no title is told. */
export const NO_TITLE = 'A todo needs a title.';

/** What leaving the title field comes to: nothing to write, the old title back with a sentence, or one edit. */
export type TitleOutcome = { kind: 'keep' } | { kind: 'refused'; sentence: string } | { kind: 'save'; to: string };

/**
 * What typing `typed` over `current` comes to. Enter on an empty title is
 * refused with a sentence and nothing is written; leaving the field empty
 * (`blur`) puts the old title back without a word. A title that is the same
 * once trimmed writes nothing either.
 */
export function titleOutcome(current: string, typed: string, how: 'enter' | 'blur'): TitleOutcome {
  const to = typed.trim();
  if (to === '') return how === 'enter' ? { kind: 'refused', sentence: NO_TITLE } : { kind: 'keep' };
  return to === current.trim() ? { kind: 'keep' } : { kind: 'save', to };
}

/** The title as the page holds it while it is being edited. */
export type TitleState = { editing: boolean; draft: string; error: string | null };

export const TITLE_AT_REST: TitleState = { editing: false, draft: '', error: null };

export type TitleEvent = { kind: 'open' } | { kind: 'type'; text: string } | { kind: 'enter' } | { kind: 'blur' } | { kind: 'escape' };

/** What one event does: the state after it, the title to write (null for none), and whether the focus goes back to the title's button. */
export type TitleStep = { state: TitleState; save: string | null; refocus: boolean };

/**
 * The title field as a person uses it. A tap opens it on the title as it
 * stands; Enter or leaving saves, where the title is new; Escape puts the old
 * title back and writes nothing. Typing never holds a newline. An empty title
 * is refused on Enter and stays open with its sentence; leaving it empty puts
 * the old title back.
 */
export function titleStep(state: TitleState, current: string, event: TitleEvent): TitleStep {
  const shut = (save: string | null, refocus: boolean): TitleStep => ({ state: { editing: false, draft: current, error: null }, save, refocus });

  if (event.kind === 'open') return { state: { editing: true, draft: current, error: null }, save: null, refocus: false };
  if (!state.editing) return { state, save: null, refocus: false };

  switch (event.kind) {
    case 'type':
      return { state: { editing: true, draft: event.text.replace(/\s*[\r\n]+\s*/g, ' '), error: null }, save: null, refocus: false };
    case 'escape':
      return shut(null, true);
    case 'enter':
    case 'blur': {
      const outcome = titleOutcome(current, state.draft, event.kind);
      if (outcome.kind === 'refused') return { state: { ...state, error: outcome.sentence }, save: null, refocus: false };
      return shut(outcome.kind === 'save' ? outcome.to : null, event.kind === 'enter');
    }
  }
}
