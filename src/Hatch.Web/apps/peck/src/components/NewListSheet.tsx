import { useEffect, useRef, useState, type FormEvent, type Ref } from 'react';
import { keep, type CallOutcome } from '../keep';
import { refusedField } from '../lib/refusedField';
import { KEY_MOST, suggestKey } from '../lib/suggestKey';
import { useSignal } from '../lib/useSignal';
import { Sheet } from './Sheet';

/** The sentence said where Hatch is not the one refusing. */
export const NEEDS_SIGNAL = 'Making a list needs signal.';

export type NewListErrors = { name?: string; key?: string; form?: string };

/** What a call that did not make the list says, and the field it is said beside. */
export function errorsFor(outcome: Exclude<CallOutcome, { kind: 'ok' }>): NewListErrors {
  switch (outcome.kind) {
    case 'refused':
      return { [refusedField(outcome.status, outcome.sentence)]: outcome.sentence };
    case 'no-signal':
      return { form: NEEDS_SIGNAL };
    case 'signed-out':
      return { form: 'Sign in again to make a list.' };
    case 'failed':
      return { form: 'Hatch could not make the list. Try again.' };
  }
}

export type NewListFormProps = {
  name: string;
  keyText: string;
  errors: NewListErrors;
  signal: boolean;
  busy: boolean;
  nameRef?: Ref<HTMLInputElement>;
  onName?: (value: string) => void;
  onKey?: (value: string) => void;
  onSubmit?: (event: FormEvent) => void;
};

/** The form alone: a name, a key, and the button, with what Hatch said beside the field it is about. */
export function NewListForm({ name, keyText, errors, signal, busy, nameRef, onName, onKey, onSubmit }: NewListFormProps) {
  return (
    <form className="peck-form" onSubmit={onSubmit} noValidate>
      <label className="peck-field">
        <span className="peck-field-label">Name</span>
        <input
          ref={nameRef}
          className="peck-input"
          type="text"
          name="name"
          autoComplete="off"
          maxLength={120}
          value={name}
          aria-invalid={errors.name ? true : undefined}
          aria-describedby={errors.name ? 'peck-new-list-name-error' : undefined}
          onChange={(event) => onName?.(event.target.value)}
        />
      </label>
      {errors.name && (
        <p id="peck-new-list-name-error" role="alert" className="peck-field-error">
          {errors.name}
        </p>
      )}
      <label className="peck-field">
        <span className="peck-field-label">Key</span>
        <input
          className="peck-input peck-input--key"
          type="text"
          name="key"
          autoComplete="off"
          autoCapitalize="characters"
          spellCheck={false}
          maxLength={KEY_MOST}
          value={keyText}
          aria-invalid={errors.key ? true : undefined}
          aria-describedby={errors.key ? 'peck-new-list-key-error' : undefined}
          onChange={(event) => onKey?.(event.target.value)}
        />
      </label>
      {errors.key && (
        <p id="peck-new-list-key-error" role="alert" className="peck-field-error">
          {errors.key}
        </p>
      )}
      {!signal && <p className="peck-field-note">{NEEDS_SIGNAL}</p>}
      {errors.form && signal && (
        <p role="alert" className="peck-field-error">
          {errors.form}
        </p>
      )}
      <div className="peck-sheet-actions">
        <button type="submit" className="peck-button" disabled={!signal || busy || name.trim() === '' || keyText.trim() === ''}>
          Make list
        </button>
      </div>
    </form>
  );
}

/** The sheet behind "New list": asks for a name and a key, makes the list, and opens it. */
export function NewListSheet({ onClose }: { onClose: () => void }) {
  const [name, setName] = useState('');
  const [keyText, setKeyText] = useState('');
  // Once the person types in the key, it is theirs and the name no longer suggests one.
  const [typedKey, setTypedKey] = useState(false);
  const [errors, setErrors] = useState<NewListErrors>({});
  const [busy, setBusy] = useState(false);
  const signal = useSignal();
  const first = useRef<HTMLInputElement>(null);

  // The dialog opens with the focus on Close. This runs after `Sheet`'s own effect, being its parent's.
  useEffect(() => {
    first.current?.focus();
  }, []);

  function changeName(value: string) {
    setName(value);
    if (!typedKey) setKeyText(suggestKey(value));
  }

  function changeKey(value: string) {
    setTypedKey(true);
    setKeyText(value.toUpperCase());
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (busy || !signal) return;
    setBusy(true);
    setErrors({});
    const trimmed = keyText.trim().toUpperCase();
    const outcome = await keep.makeList(trimmed, name.trim());
    if (outcome.kind === 'ok') {
      location.assign(`/peck/lists/${encodeURIComponent(trimmed)}`);
      return;
    }
    setErrors(errorsFor(outcome));
    setBusy(false);
  }

  return (
    <Sheet title="New list" onClose={onClose}>
      <NewListForm
        name={name}
        keyText={keyText}
        errors={errors}
        signal={signal}
        busy={busy}
        nameRef={first}
        onName={changeName}
        onKey={changeKey}
        onSubmit={(event) => void submit(event)}
      />
    </Sheet>
  );
}
