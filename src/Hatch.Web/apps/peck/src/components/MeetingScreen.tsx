import { useEffect, useMemo, useState, type FormEvent } from 'react';
import { keep } from '../keep';
import { asker, minutesIn, type Note, type Person } from '../keep/meeting';
import { fold } from '../lib/findPeople';
import { formatTime } from '../lib/formatTime';
import { heardNames } from '../lib/heardNames';
import { shapeList } from '../lib/listShape';
import { noteReading } from '../lib/noteReading';
import { isPlainClick } from '../lib/plainClick';
import { listPath, meetingPath } from '../lib/route';
import { resolveTodo } from '../lib/todoRef';
import { useBusy } from '../lib/useBusy';
import { useMeeting } from '../lib/useMeeting';
import { useNow } from '../lib/useNow';
import { go, goBack, replace } from '../lib/useRoute';
import { useShownList } from '../lib/useShownList';
import { Avatar } from './Avatar';
import { CaptureBar } from './CaptureBar';
import { CaptureChips } from './CaptureChips';
import { Sheet } from './Sheet';
import { StatusStrip } from './StatusStrip';

/** What is said where a move of the meeting did not land. */
export const NOT_KEPT = 'Peck could not keep that. Try again.';

/** "Meeting mode · 12 min in", under the meeting's name. */
export const minutesWords = (minutes: number): string => `Meeting mode · ${minutes} min in`;

/** The people chips: the first adds a person, then each person, the one asking pressed. Tapping one asks for them; tapping the pressed one, for nobody. */
export function AskerChips({ people, asking, onAdd, onChoose }: { people: readonly Person[]; asking: string | null; onAdd: () => void; onChoose: (name: string) => void }) {
  return (
    <ul className="peck-meeting-people" aria-label="Who's asking?">
      <li>
        <button type="button" className="peck-meeting-person peck-meeting-person--add" onClick={onAdd}>
          <span aria-hidden="true">+</span> Add person
        </button>
      </li>
      {people.map((person) => (
        <li key={person.name}>
          <button type="button" className="peck-meeting-person" aria-pressed={person.name === asking} onClick={() => onChoose(person.name)}>
            <Avatar name={person.name} small showName />
          </button>
        </li>
      ))}
    </ul>
  );
}

/** One captured line: when it was made, its title and what its marks set. A line counted as asked again says so, and sets nothing. */
export function NoteLine({ note, title, reading, now }: { note: Note; title: string; reading?: ReturnType<typeof noteReading>; now: Date }) {
  return (
    <li className="peck-meeting-note">
      <time className="peck-meeting-time" dateTime={new Date(note.at).toISOString()}>
        {formatTime(note.at)}
      </time>
      <div className="peck-meeting-note-body">
        <p className="peck-meeting-note-title">{title}</p>
        {note.again && <p className="peck-meeting-note-again">asked again</p>}
        {reading && <CaptureChips read={reading} now={now} />}
      </div>
    </li>
  );
}

/** What the sheet "Add person" offers: the names the list has heard, less those already here, and a name typed. */
export function AddPersonSheet({ offered, onAdd, onClose }: { offered: readonly Person[]; onAdd: (person: Person) => void; onClose: () => void }) {
  const [typed, setTyped] = useState('');
  const submit = (event: FormEvent) => {
    event.preventDefault();
    const name = typed.trim();
    if (name === '') return;
    // A typed name that is a name the list knows takes its login.
    onAdd(offered.find((one) => fold(one.name) === fold(name)) ?? { name });
  };
  return (
    <Sheet title="Add person" onClose={onClose}>
      {offered.length > 0 && (
        <ul className="peck-meeting-offered" aria-label="Names this list has heard">
          {offered.map((one) => (
            <li key={one.name}>
              <button type="button" className="peck-meeting-person" onClick={() => onAdd(one)}>
                <Avatar name={one.name} small showName />
              </button>
            </li>
          ))}
        </ul>
      )}
      <form className="peck-form" onSubmit={submit} noValidate>
        <label className="peck-field">
          <span className="peck-field-label">A new name</span>
          <input className="peck-input" type="text" name="person" autoComplete="off" maxLength={120} value={typed} onChange={(event) => setTyped(event.target.value)} />
        </label>
        <div className="peck-sheet-actions">
          <button type="submit" className="peck-button" disabled={typed.trim() === ''}>
            Add
          </button>
        </div>
      </form>
    </Sheet>
  );
}

/** Asks before the meeting is ended: its todos stay in the inbox. */
export function EndSheet({ name, onEnd, onClose, failed }: { name: string; onEnd: () => void; onClose: () => void; failed: boolean }) {
  return (
    <Sheet title="End this meeting?" onClose={onClose}>
      <p>{`${name} ends. Its todos stay in the inbox.`}</p>
      {failed && (
        <p role="alert" className="peck-field-error">
          {NOT_KEPT}
        </p>
      )}
      <div className="peck-sheet-actions">
        <button type="button" className="peck-button" onClick={onEnd}>
          End meeting
        </button>
        <button type="button" className="peck-button peck-button--quiet" onClick={onClose}>
          Keep going
        </button>
      </div>
    </Sheet>
  );
}

/**
 * `/peck/lists/{key}/meeting`: a screen for a meeting. The head has the back
 * arrow, the meeting's name, how long it has run and End meeting; under it
 * "Who's asking?" with the people chips, then "Your notes" - every line
 * captured, oldest first, each with its time, title and chips - and the
 * capture bar at the foot. Every todo made here says it came from the meeting.
 * The meeting is the phone's own (`keep.meeting`), so it works with no signal
 * and is still there when Peck is closed and opened again. The back arrow
 * leaves it running; only End meeting, once confirmed, ends it.
 */
export function MeetingScreen({ listKey }: { listKey: string }) {
  const running = useMeeting();
  const state = useShownList(listKey);
  const now = useNow();
  const [adding, setAdding] = useState(false);
  const [ending, setEnding] = useState(false);
  const [failed, setFailed] = useState(false);
  // The reader, so that a todo their own agent has is not counted among today's.
  const [ownerName, setOwnerName] = useState<string | undefined>(undefined);
  useEffect(() => {
    let live = true;
    void keep.owner().then((owner) => {
      if (live) setOwnerName(owner?.name);
    });
    return () => {
      live = false;
    };
  }, []);
  const meeting = running.ready && running.meeting?.list === listKey ? running.meeting : undefined;
  // A new version of Peck waits while a meeting runs.
  useBusy(meeting !== undefined, 'meeting');

  const found = state.kind === 'found' ? state.list : null;
  const todays = useMemo(() => (found ? new Set(shapeList(found.full, now, ownerName).before.map((todo) => todo.key)) : new Set<string>()), [found, now, ownerName]);

  const back = () => goBack(listPath(listKey));

  const move = async (run: () => Promise<void>) => {
    setFailed(false);
    try {
      await run();
      return true;
    } catch {
      setFailed(true);
      return false;
    }
  };

  const head = (
    <header className="peck-masthead peck-todo-masthead peck-meeting-masthead">
      <button type="button" className="peck-todo-back" onClick={back} aria-label="Back to the list">
        <span aria-hidden="true">‹</span>
      </button>
      <div className="peck-todo-masthead-text">
        <h1 className="peck-meeting-name">{meeting?.name ?? 'Meeting mode'}</h1>
        {meeting && <p className="peck-count peck-meeting-minutes">{minutesWords(minutesIn(meeting, now.getTime()))}</p>}
      </div>
      {meeting && (
        <button type="button" className="peck-button peck-button--quiet peck-meeting-end" onClick={() => setEnding(true)}>
          End meeting
        </button>
      )}
    </header>
  );

  if (!running.ready || state.kind === 'loading') {
    return (
      <>
        {head}
        <StatusStrip />
        <main className="peck-page peck-list-page" />
      </>
    );
  }

  if (!meeting) {
    const elsewhere = running.meeting;
    return (
      <>
        {head}
        <StatusStrip />
        <main className="peck-page peck-list-page">
          <p role="status" className="peck-list-notice">
            {elsewhere ? `${elsewhere.name} is the meeting running on this phone.` : 'No meeting is running here.'}
          </p>
          <p>
            <a
              className="peck-button"
              href={elsewhere ? meetingPath(elsewhere.list) : listPath(listKey)}
              onClick={(event) => {
                if (!isPlainClick(event)) return;
                event.preventDefault();
                go(elsewhere ? meetingPath(elsewhere.list) : listPath(listKey));
              }}
            >
              {elsewhere ? 'Go to it' : 'Back to the list'}
            </a>
          </p>
        </main>
      </>
    );
  }

  const full = found?.full;
  const offered: Person[] = full
    ? heardNames(found.heard, [...full.open, ...full.closed], full.members, '@')
        .filter((one) => !meeting.people.some((here) => fold(here.name) === fold(one.name)))
        .map((one) => ({ name: one.name, ...(one.personId ? { personId: one.personId } : {}) }))
    : [];

  const chosen = asker(meeting);
  const lineFor = (note: Note) => {
    // An `again` note made no todo: its id is its comment's, so there is nothing to look up.
    if (note.again) return <NoteLine key={note.id} note={note} title={note.title} now={now} />;
    const todo = found ? resolveTodo(found, note.id) : undefined;
    return <NoteLine key={note.id} note={note} title={todo?.title ?? note.title} reading={todo ? noteReading(todo, todays.has(todo.key)) : undefined} now={now} />;
  };

  return (
    <>
      {head}
      <StatusStrip />
      <main className="peck-page peck-list-page peck-meeting-page">
        {state.kind === 'none' && (
          <p role="alert" className="peck-list-notice">
            {`${listKey} isn’t a list on this phone, or you’re not on it.`}
          </p>
        )}
        <section>
          <h2 className="peck-label peck-meeting-label">Who's asking?</h2>
          <AskerChips people={meeting.people} asking={meeting.asking} onAdd={() => setAdding(true)} onChoose={(name) => void move(() => keep.chooseAsker(name))} />
          {failed && !ending && (
            <p role="alert" className="peck-field-error">
              {NOT_KEPT}
            </p>
          )}
        </section>
        <section>
          <h2 className="peck-label peck-list-section-head peck-meeting-label">
            <span>Your notes</span>
            <span className="peck-count">{meeting.notes.length}</span>
          </h2>
          {meeting.notes.length === 0 ? (
            <p className="peck-list-section-empty">Type an ask below. Each line is kept with the time.</p>
          ) : (
            <ol className="peck-meeting-notes">{meeting.notes.map(lineFor)}</ol>
          )}
        </section>
      </main>
      {adding && (
        <AddPersonSheet
          offered={offered}
          onClose={() => setAdding(false)}
          onAdd={(person) => {
            setAdding(false);
            void move(() => keep.addPerson(person));
          }}
        />
      )}
      {ending && (
        <EndSheet
          name={meeting.name}
          failed={failed}
          onClose={() => setEnding(false)}
          onEnd={() =>
            void move(() => keep.endMeeting()).then((ended) => {
              if (!ended) return;
              setEnding(false);
              replace(listPath(listKey));
            })
          }
        />
      )}
      <CaptureBar listKey={listKey} meeting={{ name: meeting.name, asker: chosen, people: meeting.people }} />
    </>
  );
}
