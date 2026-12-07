import { useEffect, useId, useLayoutEffect, useRef, useState } from 'react';
import { TITLE_AT_REST, titleStep, type TitleEvent, type TitleState } from '../lib/titleEdit';

export interface TitleViewProps {
  title: string;
  state: TitleState;
  onOpen: () => void;
  onType: (text: string) => void;
  onEnter: () => void;
  onBlur: () => void;
  onEscape: () => void;
}

/** The title as drawn: a button that wraps, or, once tapped, a textarea that grows with it. Pure, given what `EditableTitle` holds. */
export function TitleView({ title, state, onOpen, onType, onEnter, onBlur, onEscape }: TitleViewProps) {
  const errorId = useId();
  const input = useRef<HTMLTextAreaElement>(null);
  const button = useRef<HTMLButtonElement>(null);

  // Opening puts the cursor at the end of the title; the field is the height of what is in it.
  useEffect(() => {
    if (!state.editing) return;
    const field = input.current;
    if (!field) return;
    if (document.activeElement !== field) {
      field.focus();
      field.setSelectionRange(field.value.length, field.value.length);
    }
  }, [state.editing]);

  useLayoutEffect(() => {
    const field = input.current;
    if (!field) return;
    field.style.height = 'auto';
    field.style.height = `${field.scrollHeight}px`;
  }, [state.editing, state.draft]);

  return (
    <h1 className="peck-headline peck-title">
      {state.editing ? (
        <>
          <textarea
            ref={input}
            className="peck-title-input"
            aria-label="Title"
            aria-invalid={state.error ? true : undefined}
            aria-describedby={state.error ? errorId : undefined}
            enterKeyHint="done"
            rows={1}
            value={state.draft}
            onChange={(event) => onType(event.target.value)}
            onBlur={onBlur}
            onKeyDown={(event) => {
              if (event.key === 'Enter') {
                event.preventDefault();
                onEnter();
              } else if (event.key === 'Escape') {
                // The field's own: a sheet or the page behind never sees it.
                event.preventDefault();
                event.stopPropagation();
                onEscape();
              }
            }}
          />
          {state.error && (
            <span id={errorId} role="alert" className="peck-field-error peck-title-error">
              {state.error}
            </span>
          )}
        </>
      ) : (
        <button ref={button} type="button" className="peck-title-button" aria-label={`Title: ${title}. Edit`} onClick={onOpen}>
          {title}
        </button>
      )}
    </h1>
  );
}

/**
 * The todo's title, changed where it stands: a tap makes it a field, Enter or
 * leaving saves it, Escape puts the old one back. What each of those comes to
 * is `lib/titleEdit.ts`'s; this holds the state and the focus.
 */
export function EditableTitle({ title, onSave }: { title: string; onSave: (to: string) => void }) {
  const [state, setState] = useState<TitleState>(TITLE_AT_REST);
  // What the next event reads: an Enter and the blur its own removal brings arrive in one tick, and the second must see the field shut.
  const held = useRef(state);
  const refocus = useRef(false);
  const wrap = useRef<HTMLDivElement>(null);

  const dispatch = (event: TitleEvent) => {
    const step = titleStep(held.current, title, event);
    held.current = step.state;
    setState(step.state);
    if (step.refocus) refocus.current = true;
    if (step.save !== null) onSave(step.save);
  };

  // Enter and Escape give the focus back to the title's button once it is drawn again; leaving does not take it from where the person went.
  useEffect(() => {
    if (state.editing || !refocus.current) return;
    refocus.current = false;
    wrap.current?.querySelector<HTMLButtonElement>('.peck-title-button')?.focus();
  }, [state.editing]);

  return (
    <div ref={wrap}>
      <TitleView
        title={title}
        state={state}
        onOpen={() => dispatch({ kind: 'open' })}
        onType={(text) => dispatch({ kind: 'type', text })}
        onEnter={() => dispatch({ kind: 'enter' })}
        onBlur={() => dispatch({ kind: 'blur' })}
        onEscape={() => dispatch({ kind: 'escape' })}
      />
    </div>
  );
}
