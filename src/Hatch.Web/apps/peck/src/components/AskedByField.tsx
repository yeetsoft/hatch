import { useState } from 'react';
import type { AskedByValue } from '../keep/changes';
import type { TodoFull } from '../keep/types';
import { askedByChoices, NOBODY, nameToAdd, ADD_NAME_LIMIT } from '../lib/askedByChoices';
import { Avatar } from './Avatar';
import { ChosenField } from './ChosenField';

/** A box to type a name this list has not heard from, with an Add button beside it. */
export function AddName({ onAdd }: { onAdd: (name: string) => void }) {
  const [typed, setTyped] = useState('');
  const name = nameToAdd(typed);

  return (
    <form
      className="peck-add-name"
      onSubmit={(event) => {
        event.preventDefault();
        if (name !== null) onAdd(name);
      }}
    >
      <input
        className="peck-field-input"
        type="text"
        aria-label="Someone else"
        placeholder="Someone else"
        autoComplete="off"
        maxLength={ADD_NAME_LIMIT}
        enterKeyHint="done"
        value={typed}
        onChange={(event) => setTyped(event.target.value)}
      />
      <button type="submit" className="peck-comment-send" disabled={name === null}>
        Add
      </button>
    </form>
  );
}

/** Who asked, as a button that opens the names this list has heard from, most recent first, and Nobody. */
export function AskedByField({ askedBy, askers, onSave }: { askedBy: TodoFull['askedBy']; askers: readonly string[]; onSave: (to: AskedByValue) => void }) {
  const name = askedBy?.name || null;

  return (
    <ChosenField
      name="Asked by"
      value={name ?? 'nobody'}
      sheetTitle="Asked by"
      choices={askedByChoices(askers, name)}
      onChoose={(id) => onSave(id === NOBODY ? {} : { name: id })}
      under={(close) => (
        <AddName
          onAdd={(added) => {
            onSave({ name: added });
            close();
          }}
        />
      )}
    >
      {name ? <Avatar name={name} showName small /> : 'Nobody said'}
    </ChosenField>
  );
}
