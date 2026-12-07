import { useEffect, useRef, useState, type Ref } from 'react';
import { keep, type CallOutcome, type Person, type TodoFull } from '../keep';
import { findPeople } from '../lib/findPeople';
import { useSignal } from '../lib/useSignal';
import { AgentField } from './AgentField';
import { Avatar } from './Avatar';
import { Sheet } from './Sheet';

/** Said under the people, for the owner, where there is no signal to change them by. */
export const PEOPLE_NEED_SIGNAL = 'Changing people needs signal.';

export type Member = { personId: string; name: string; role: string; agent?: string | null };

/** The reader's own agent's name, by matching their own member row by name; null where they have none. */
export function agentNameOf(members: readonly Member[], ownName: string | undefined): string | null {
  return members.find((member) => member.name === ownName)?.agent ?? null;
}

/** How many of a list's open todos a key assignee named `agentName` holds; what comes back if it is taken out. */
export function openCountFor(open: readonly Pick<TodoFull, 'assignee'>[], agentName: string | null): number {
  return open.filter((todo) => todo.assignee?.kind === 'key' && todo.assignee.name === agentName).length;
}

/** What a call that did not change the people says. */
export function peopleSentence(outcome: Exclude<CallOutcome, { kind: 'ok' }>): string {
  switch (outcome.kind) {
    case 'refused':
      return outcome.sentence;
    case 'no-signal':
      return PEOPLE_NEED_SIGNAL;
    case 'signed-out':
      return 'Sign in again to change who is in this list.';
    case 'failed':
      return 'Hatch could not change who is in this list. Try again.';
  }
}

export type PeopleBodyProps = {
  listKey: string;
  members: readonly Member[];
  /** Who is signed in, by name as everywhere in Peck; their own row has no Remove. */
  ownName: string | undefined;
  isOwner: boolean;
  signal: boolean;
  busy: boolean;
  typed: string;
  /** Who the search offers; empty until something is typed. */
  found: readonly Person[];
  /** True where Hatch's people were asked for and could not be read. */
  readFailed: boolean;
  sentence: string | null;
  /** The list's open todos, for the agent row to count the outgoing agent's own among. */
  open: readonly Pick<TodoFull, 'assignee'>[];
  searchRef?: Ref<HTMLInputElement>;
  onType?: (value: string) => void;
  onAdd?: (person: Person) => void;
  onRemove?: (member: Member) => void;
};

/** What the sheet says and offers, for one state: the reader's own agent, the people, and for the owner a way to add and remove. */
export function PeopleBody({ listKey, members, ownName, isOwner, signal, busy, typed, found, readFailed, sentence, open, searchRef, onType, onAdd, onRemove }: PeopleBodyProps) {
  const owners = members.filter((member) => member.role === 'owner').map((member) => member.name);
  const locked = !signal || busy;
  const searching = typed.trim() !== '';
  const agentName = agentNameOf(members, ownName);
  const openCount = openCountFor(open, agentName);

  return (
    <>
      <AgentField listKey={listKey} agentName={agentName} openCount={openCount} />
      {owners.length > 0 && <p>{owners.length === 1 ? `${owners[0]} owns this list.` : `${owners.join(' and ')} own this list.`}</p>}
      <ul className="peck-people-rows">
        {members.map((member) => (
          <li key={member.personId} className="peck-people-row">
            <Avatar name={member.name} showName />
            {member.role === 'owner' && <span className="peck-people-role peck-count">Owner</span>}
            {isOwner && member.name !== ownName && (
              <button type="button" className="peck-sheet-choice peck-people-button" disabled={locked} aria-label={`Remove ${member.name}`} onClick={() => onRemove?.(member)}>
                Remove
              </button>
            )}
          </li>
        ))}
      </ul>
      {isOwner && (
        <div className="peck-people-add">
          <label className="peck-field">
            <span className="peck-field-label">Add a person</span>
            <input
              ref={searchRef}
              className="peck-input"
              type="search"
              name="person"
              autoComplete="off"
              spellCheck={false}
              placeholder="Part of a name"
              value={typed}
              disabled={!signal}
              onChange={(event) => onType?.(event.target.value)}
            />
          </label>
          {signal && searching && readFailed && <p className="peck-field-note">Peck could not read who can be added.</p>}
          {signal && searching && !readFailed && found.length === 0 && <p className="peck-field-note">Nobody else matches.</p>}
          {found.length > 0 && (
            <ul className="peck-people-rows">
              {found.map((person) => (
                <li key={person.id} className="peck-people-row">
                  <Avatar name={person.name} showName />
                  <button type="button" className="peck-sheet-choice peck-people-button" disabled={locked} aria-label={`Add ${person.name}`} onClick={() => onAdd?.(person)}>
                    Add
                  </button>
                </li>
              ))}
            </ul>
          )}
          {!signal && <p className="peck-field-note">{PEOPLE_NEED_SIGNAL}</p>}
        </div>
      )}
      {sentence !== null && (
        <p role="alert" className="peck-field-error">
          {sentence}
        </p>
      )}
    </>
  );
}

/**
 * The sheet behind the other people's avatars: who is in the list and who owns
 * it. The owner may add a person, found by typing part of a name, and remove
 * one; anybody else sees the same and can change nothing.
 */
export function PeopleSheet({
  listKey,
  members,
  ownName,
  isOwner,
  open,
  onClose,
}: {
  listKey: string;
  members: readonly Member[];
  ownName: string | undefined;
  isOwner: boolean;
  /** The list's open todos, for the agent row to count the outgoing agent's own among. */
  open: readonly Pick<TodoFull, 'assignee'>[];
  onClose: () => void;
}) {
  const signal = useSignal();
  const [people, setPeople] = useState<Person[] | null>(null);
  const [asked, setAsked] = useState(false);
  const [typed, setTyped] = useState('');
  const [busy, setBusy] = useState(false);
  const [sentence, setSentence] = useState<string | null>(null);
  const search = useRef<HTMLInputElement>(null);

  // Only the owner adds anybody, so only the owner has the people read. Read again when signal returns.
  useEffect(() => {
    if (!isOwner || !signal) return;
    let live = true;
    void keep.readPeople().then((read) => {
      if (!live) return;
      setPeople(read);
      setAsked(true);
    });
    return () => {
      live = false;
    };
  }, [isOwner, signal]);

  // The dialog opens with the focus on Close. This runs after `Sheet`'s own effect, being its parent's.
  // Somebody who can change nothing keeps it there.
  useEffect(() => {
    if (isOwner) search.current?.focus();
  }, [isOwner]);

  const found = people ? findPeople(people, members.map((member) => member.personId), typed) : [];

  async function change(go: () => Promise<CallOutcome>, then?: () => void) {
    if (busy || !signal) return;
    setBusy(true);
    setSentence(null);
    const outcome = await go();
    setBusy(false);
    if (outcome.kind === 'ok') then?.();
    else setSentence(peopleSentence(outcome));
  }

  return (
    <Sheet title="People in this list" onClose={onClose}>
      <PeopleBody
        listKey={listKey}
        members={members}
        ownName={ownName}
        isOwner={isOwner}
        signal={signal}
        busy={busy}
        typed={typed}
        found={found}
        readFailed={asked && people === null}
        sentence={sentence}
        open={open}
        searchRef={search}
        onType={(value) => {
          setTyped(value);
          setSentence(null);
        }}
        onAdd={(person) =>
          void change(
            () => keep.addMember(listKey, person.id),
            () => {
              setTyped('');
              search.current?.focus();
            },
          )
        }
        onRemove={(member) =>
          void change(
            () => keep.removeMember(listKey, member.personId),
            () => search.current?.focus(),
          )
        }
      />
    </Sheet>
  );
}
