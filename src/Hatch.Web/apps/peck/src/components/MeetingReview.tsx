import { useEffect, useMemo, useRef, useState } from 'react';
import { keep } from '../keep';
import type { ListMember } from '../keep/types';
import { formatTime } from '../lib/formatTime';
import { shapeList } from '../lib/listShape';
import { countsOf, countsWords, choiceChanges, finishReview, KEEP, repeatRows, reviewRows, type Choice, type Counts, type RepeatRow, type ReviewRow } from '../lib/meetingReview';
import { noteReading } from '../lib/noteReading';
import { isPlainClick } from '../lib/plainClick';
import { listPath, meetingPath } from '../lib/route';
import { useBusy } from '../lib/useBusy';
import { useMeeting } from '../lib/useMeeting';
import { useNow } from '../lib/useNow';
import { go, goBack, replace } from '../lib/useRoute';
import { useShownList } from '../lib/useShownList';
import { Avatar } from './Avatar';
import { CaptureChips } from './CaptureChips';
import { NOT_KEPT } from './MeetingScreen';
import { Sheet } from './Sheet';
import { StatusStrip } from './StatusStrip';

/** The three things a review does with a todo, in the order they are drawn. */
const CHOICES = ['keep', 'drop', 'give'] as const;

/** What the Give button says: Give, or Give and who. */
export const giveWords = (choice: Choice): string => (choice.kind === 'give' ? `Give · ${choice.name}` : 'Give');

/**
 * The three choices for one todo as a group of pressed buttons: the one chosen is pressed, and Keep is chosen
 * until another is. Pressing Give asks for who (`onGive`); Keep and Drop are made at once.
 */
export function ReviewChoices({ title, choice, onKeep, onDrop, onGive }: { title: string; choice: Choice; onKeep: () => void; onDrop: () => void; onGive: () => void }) {
  const press = { keep: onKeep, drop: onDrop, give: onGive };
  return (
    <div className="peck-review-choices" role="group" aria-label={`What to do with ${title}`}>
      {CHOICES.map((kind) => (
        <button key={kind} type="button" className="peck-review-choice" aria-pressed={choice.kind === kind} onClick={press[kind]}>
          {kind === 'give' ? giveWords(choice) : kind === 'keep' ? 'Keep' : 'Drop'}
        </button>
      ))}
    </div>
  );
}

/** One todo the meeting made: when, its title and chips, and the three choices. A todo that cannot be changed has none. */
export function ReviewRowView({
  row,
  choice,
  today,
  now,
  onKeep,
  onDrop,
  onGive,
}: {
  row: ReviewRow;
  choice: Choice;
  today: boolean;
  now: Date;
  onKeep: () => void;
  onDrop: () => void;
  onGive: () => void;
}) {
  return (
    <li className="peck-meeting-note peck-review-row">
      <time className="peck-meeting-time" dateTime={new Date(row.note.at).toISOString()}>
        {formatTime(row.note.at)}
      </time>
      <div className="peck-meeting-note-body">
        <p className="peck-meeting-note-title">{row.title}</p>
        {row.todo && <CaptureChips read={noteReading(row.todo, today)} now={now} />}
        {row.open && <ReviewChoices title={row.title} choice={choice} onKeep={onKeep} onDrop={onDrop} onGive={onGive} />}
      </div>
    </li>
  );
}

/** The lines counted as asked again, each with the todo it was counted against. Plain text: nothing here changes. */
export function AskedAgain({ rows }: { rows: readonly RepeatRow[] }) {
  if (rows.length === 0) return null;
  return (
    <section>
      <h2 className="peck-label peck-list-section-head peck-meeting-label">
        <span>Asked again</span>
        <span className="peck-count">{rows.length}</span>
      </h2>
      <ul className="peck-meeting-notes peck-review-again">
        {rows.map((row) => (
          <li key={row.note.id} className="peck-meeting-note">
            <time className="peck-meeting-time" dateTime={new Date(row.note.at).toISOString()}>
              {formatTime(row.note.at)}
            </time>
            <div className="peck-meeting-note-body">
              <p className="peck-meeting-note-title">{row.title}</p>
              <p className="peck-review-against">{`Counted against ${row.against}`}</p>
            </div>
          </li>
        ))}
      </ul>
    </section>
  );
}

/** The sheet Give opens: the list's people, each an avatar and a name. Picking one gives the todo to them. */
export function GiveSheet({ members, onPick, onClose }: { members: readonly ListMember[]; onPick: (member: ListMember) => void; onClose: () => void }) {
  return (
    <Sheet title="Give to" onClose={onClose}>
      {members.length === 0 ? (
        <p>Nobody else is on this list yet.</p>
      ) : (
        <ul className="peck-meeting-offered" aria-label="People on this list">
          {members.map((member) => (
            <li key={member.personId}>
              <button type="button" className="peck-meeting-person" onClick={() => onPick(member)}>
                <Avatar name={member.name} small showName />
              </button>
            </li>
          ))}
        </ul>
      )}
    </Sheet>
  );
}

/** The head: the back arrow, the meeting's name, and what it made. */
function ReviewHead({ name, counts, onBack }: { name: string; counts?: Counts; onBack: () => void }) {
  return (
    <header className="peck-masthead peck-todo-masthead peck-meeting-masthead">
      <button type="button" className="peck-todo-back" onClick={onBack} aria-label="Back to the meeting">
        <span aria-hidden="true">‹</span>
      </button>
      <div className="peck-todo-masthead-text">
        <h1 className="peck-meeting-name">{name}</h1>
        {counts && <p className="peck-count peck-meeting-minutes">{countsWords(counts)}</p>}
      </div>
    </header>
  );
}

/**
 * `/peck/lists/{key}/meeting/review`: what End meeting opens. The meeting's name, how long it ran and what it made,
 * then each todo it made with Keep, Drop and Give (Keep until another is pressed, so a person can walk past), then
 * the lines counted as asked again, which nothing here changes. Done writes every choice through the queue, ends
 * the meeting and goes to the list. The back arrow returns to the meeting, still running; nothing is written until
 * Done. Choices are held here, so a reload starts them all at Keep.
 */
export function MeetingReview({ listKey }: { listKey: string }) {
  const running = useMeeting();
  const state = useShownList(listKey);
  const now = useNow();
  const [choices, setChoices] = useState<Record<string, Choice>>({});
  const [giving, setGiving] = useState<string | null>(null);
  const [failed, setFailed] = useState(false);
  const [working, setWorking] = useState(false);
  const [finished, setFinished] = useState(false);
  // The todos written already, so a retry after a failure does not write them twice.
  const written = useRef(new Set<string>());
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
  useBusy(meeting !== undefined, 'meeting');

  const found = state.kind === 'found' ? state.list : null;
  const todays = useMemo(() => (found ? new Set(shapeList(found.full, now, ownerName).before.map((todo) => todo.key)) : new Set<string>()), [found, now, ownerName]);

  const back = () => goBack(meetingPath(listKey));
  const choiceOf = (key: string): Choice => choices[key] ?? KEEP;
  const choose = (key: string, choice: Choice) => setChoices((held) => ({ ...held, [key]: choice }));

  if (!running.ready || state.kind === 'loading' || finished) {
    return (
      <>
        <ReviewHead name={meeting?.name ?? 'Review'} onBack={back} />
        <StatusStrip />
        <main className="peck-page peck-list-page" />
      </>
    );
  }

  if (!meeting) {
    const elsewhere = running.meeting;
    return (
      <>
        <ReviewHead name="Review" onBack={() => goBack(listPath(listKey))} />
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

  const rows = reviewRows(meeting, found ?? undefined);
  const again = repeatRows(meeting, found ?? undefined);
  const full = found?.full;
  // Whether a row still shows its choices: it is open, or it is the drop this review has just written, closed now.
  const changeable = (row: ReviewRow) => row.open || (row.todo?.state === 'dropped' && choiceOf(row.todo.key).kind === 'drop');

  const done = async () => {
    if (working || !full) return;
    setWorking(true);
    setFailed(false);
    const writings = rows.flatMap((row) => (row.todo && row.open ? [{ key: row.todo.key, changes: choiceChanges(full, row.todo.key, choiceOf(row.todo.key)) }] : []));
    const ended = await finishReview(writings, written.current, (change) => keep.change(change), () => keep.endMeeting());
    if (!ended) {
      setFailed(true);
      setWorking(false);
      return;
    }
    setFinished(true);
    replace(listPath(listKey));
  };

  return (
    <>
      <ReviewHead name={meeting.name} counts={countsOf(meeting, now.getTime())} onBack={back} />
      <StatusStrip />
      <main className="peck-page peck-list-page peck-meeting-page peck-review-page">
        {state.kind === 'none' && (
          <p role="alert" className="peck-list-notice">
            {`${listKey} isn’t a list on this phone, or you’re not on it.`}
          </p>
        )}
        <section>
          <h2 className="peck-label peck-list-section-head peck-meeting-label">
            <span>Todos made</span>
            <span className="peck-count">{rows.length}</span>
          </h2>
          {rows.length === 0 ? (
            <p className="peck-list-section-empty">This meeting made no todos.</p>
          ) : (
            <ol className="peck-meeting-notes">
              {rows.map((row) => {
                const key = row.todo?.key ?? row.note.id;
                return (
                  <ReviewRowView
                    key={row.note.id}
                    row={{ ...row, open: changeable(row) }}
                    choice={choiceOf(key)}
                    today={todays.has(key)}
                    now={now}
                    onKeep={() => choose(key, KEEP)}
                    onDrop={() => choose(key, { kind: 'drop' })}
                    onGive={() => setGiving(key)}
                  />
                );
              })}
            </ol>
          )}
        </section>
        <AskedAgain rows={again} />
        <div className="peck-review-foot">
          {failed && (
            <p role="alert" className="peck-field-error">
              {NOT_KEPT}
            </p>
          )}
          <button type="button" className="peck-button peck-review-done" disabled={working || !full} onClick={() => void done()}>
            Done
          </button>
        </div>
      </main>
      {giving !== null && (
        <GiveSheet
          members={full?.members ?? []}
          onClose={() => setGiving(null)}
          onPick={(member) => {
            choose(giving, { kind: 'give', personId: member.personId, name: member.name });
            setGiving(null);
          }}
        />
      )}
    </>
  );
}
