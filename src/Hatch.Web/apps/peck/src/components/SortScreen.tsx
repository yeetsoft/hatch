import { useEffect, useRef, useState } from 'react';
import { keep, type ChangeInput, type ShownTodo } from '../keep';
import type { ListMember } from '../keep/types';
import { UNDO_MS } from '../keep/pickTimer';
import { clearHeld, heldStore, stashHeld } from '../lib/heldChoice';
import { ageWords } from '../lib/ageWords';
import { givenWords } from '../lib/givenWords';
import { landedOf, landedWords } from '../lib/landed';
import { myInbox } from '../lib/inbox';
import { onceEach } from '../lib/onceEach';
import { isPlainClick } from '../lib/plainClick';
import { listPath } from '../lib/route';
import { sortPlace } from '../lib/sortPlace';
import { sortWalk } from '../lib/sortWalk';
import { go } from '../lib/useRoute';
import { useNow } from '../lib/useNow';
import { useShownList } from '../lib/useShownList';
import { makeInOrder } from '../lib/useClosing';
import { Avatar } from './Avatar';
import { ChoiceList } from './FieldSheet';
import { LandedMark } from './LandedMark';
import { PeckMark } from '@hatch/ui/peckMarkIcon';
import { HatchEntry } from './HatchEntry';
import { Sheet } from './Sheet';
import { sourceLabel, SourceMark } from './SourceMark';
import { StatusStrip } from './StatusStrip';

/** A key that is no list on this phone, or one the person is not in. */
export const noticeFor = (key: string): string => `${key} isn’t a list on this phone, or you’re not on it.`;

type Choice = 'today' | 'later' | 'drop';

/** What each choice is called, for the undo bar and the screen reader. */
const LABEL: Record<Choice, string> = { today: 'Today', later: 'Later', drop: 'Dropped' };

/** One choice waiting out its undo window before it is sent. */
type Pending = {
  key: string;
  title: string;
  what: string;
  changes: ChangeInput[];
  /** What `laterAnchor` held before this choice, to put back on Undo. */
  previousLaterAnchor: string | null;
};

export function OneTodo({
  todo,
  now,
  position,
  total,
  members,
  ownerName,
  canGive,
  onToday,
  onLater,
  onGive,
  onDrop,
  onSkip,
}: {
  todo: ShownTodo;
  now: Date;
  position: number;
  total: number;
  /** The list's people, and the person's own name, for whose agent wrote a draft. */
  members?: readonly ListMember[];
  ownerName?: string;
  canGive: boolean;
  onToday: () => void;
  onLater: () => void;
  onGive: () => void;
  onDrop: () => void;
  onSkip: () => void;
}) {
  const titleRef = useRef<HTMLHeadingElement>(null);

  useEffect(() => {
    titleRef.current?.focus();
  }, [todo.key]);

  const asker = todo.askedBy?.name;
  const source = todo.source;
  const given = givenWords(todo, { members, ownerName });
  const landed = landedOf(todo);

  return (
    <>
      <p className="peck-sort-progress peck-count" role="status">{`${position} of ${total}`}</p>
      <div className="peck-card peck-sort-card">
        {landed && <LandedMark landed={landed} quiet />}
        <h2 className="peck-sort-title" ref={titleRef} tabIndex={-1}>
          {landed && <span className="peck-sr-only">{`${landedWords(landed)}. `}</span>}
          {todo.title}
        </h2>
        <div className="peck-sort-meta">
          {asker && (
            <span className="peck-row-asker">
              <Avatar name={asker} showName small />
            </span>
          )}
          <span className="peck-row-age peck-count">{ageWords(todo.createdAt, now)}</span>
        </div>
        {given && <p className="peck-sort-given">{given.line}</p>}
        {/* A draft is not something anybody said, so it has no quote marks, and only its first lines show. */}
        {given?.note && (
          <blockquote className={given.draft ? 'peck-sort-note peck-sort-note--draft' : 'peck-sort-note'}>
            {/* A blank line would take one of the draft's three. */}
            {given.draft ? given.note.replace(/\n\s*\n/g, '\n') : `“${given.note}”`}
          </blockquote>
        )}
        {source && (
          <p className="peck-sort-source">
            <SourceMark kind={source.kind} className="peck-row-source" />
            {sourceLabel(source.kind)}
            {source.quote && <span className="peck-sort-quote">“{source.quote}”</span>}
          </p>
        )}
      </div>
      <div className="peck-sort-choices">
        <button type="button" className="peck-button peck-sort-choice" onClick={onToday}>
          Today
        </button>
        <button type="button" className="peck-button peck-sort-choice" onClick={onLater}>
          Later
        </button>
        {canGive && (
          <button type="button" className="peck-button peck-button--quiet peck-sort-choice" onClick={onGive}>
            Give to someone
          </button>
        )}
        <button type="button" className="peck-button peck-button--quiet peck-sort-choice" onClick={onDrop}>
          Drop
        </button>
      </div>
      <button type="button" className="peck-sort-skip" onClick={onSkip}>
        Skip
      </button>
    </>
  );
}

/**
 * `/peck/lists/{list key}/sort`: one inbox todo at a time, oldest first, with
 * Today, Later, Give to someone and Drop under it. Each choice places the
 * todo through the queue (`lib/sortPlace.ts`), then the next todo shows. A
 * choice waits out its undo window before it is sent - HA-3027's
 * "defer-commit" - so Undo never has to send the reverse of one Hatch may
 * already have settled; a second choice, or leaving the screen, sends the one
 * before it at once. Skip leaves a todo in the inbox and moves it to the end
 * of this walk, so it comes back once everybody else is through.
 */
export function SortScreen({ listKey }: { listKey: string }) {
  const state = useShownList(listKey);
  const now = useNow();
  const [ownerName, setOwnerName] = useState<string | undefined>(undefined);
  const [skipped, setSkipped] = useState<string[]>([]);
  // Todos chosen in this walk. The list is read again only after a choice is sent, so until then it still holds them.
  const [chosen, setChosen] = useState<string[]>([]);
  const [laterAnchor, setLaterAnchor] = useState<string | null>(null);
  const [processed, setProcessed] = useState(0);
  const [pending, setPending] = useState<Pending | null>(null);
  const [giving, setGiving] = useState(false);
  const making = useRef(new Set<string>());
  const pendingRef = useRef<Pending | null>(null);
  pendingRef.current = pending;

  useEffect(() => {
    let live = true;
    void keep.owner().then((owner) => {
      if (live) setOwnerName(owner?.name);
    });
    return () => {
      live = false;
    };
  }, []);

  const send = (change: ChangeInput) => keep.change(change);

  // A choice is sent once, whoever asks: the timer below, the next choice, Back to the list, or leaving the screen.
  // A second ask, even after the send has ended, waits on the first and sends nothing.
  const [flush] = useState(() =>
    onceEach(async (held: Pending) => {
      clearHeld(heldStore());
      let kept = false;
      await makeInOrder(making.current, held.key, held.changes, send, () => {
        kept = true;
      });
      // Refused or not saved: the todo is as it was, so it comes back.
      if (!kept) setChosen((rows) => rows.filter((key) => key !== held.key));
    }),
  );

  // A choice nobody took back sends itself once its window is up, so a walk left on this screen still reaches the queue.
  useEffect(() => {
    if (!pending) return;
    const timer = setTimeout(() => {
      setPending((held) => {
        if (held) void flush(held);
        return null;
      });
    }, UNDO_MS);
    return () => clearTimeout(timer);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [pending?.key]);

  // Leaving the screen by a route change sends whatever is still waiting out its window.
  // A reload, a closed tab or a hard load runs no cleanup, so a choice is also kept in the browser's own store while it waits (HA-3371): Peck sends what it finds there when it next starts.
  useEffect(
    () => () => {
      if (pendingRef.current) void flush(pendingRef.current);
    },
    [flush],
  );

  const full = state.kind === 'found' ? state.list.full : null;
  const inbox = full ? myInbox(full, ownerName) : [];
  const walk = sortWalk(inbox, skipped, chosen);
  const current = walk[0];
  const total = processed + walk.length;

  async function choose(todo: ShownTodo, choice: Choice | 'give', assigneeId?: string) {
    const held = pending;
    if (held) await flush(held);

    const fresh = (await keep.shownList(listKey))?.full ?? full;
    if (!fresh) return;

    const changes: ChangeInput[] =
      choice === 'give'
        ? [{ kind: 'assign', todo: todo.key, assignee: { kind: 'person', id: assigneeId ?? '' } }]
        : choice === 'drop'
          ? [{ kind: 'state', todo: todo.key, state: 'dropped' }]
          : sortPlace(fresh, todo.key, choice, laterAnchor);

    const member = choice === 'give' ? fresh.members.find((one) => one.personId === assigneeId) : undefined;
    const what = choice === 'give' ? `Given to ${member?.name ?? 'somebody'}` : LABEL[choice];

    setSkipped((rows) => rows.filter((key) => key !== todo.key));
    stashHeld(heldStore(), changes);
    setChosen((rows) => [...rows, todo.key]);
    setPending({ key: todo.key, title: todo.title, what, changes, previousLaterAnchor: laterAnchor });
    setProcessed((count) => count + 1);
    if (choice === 'later') setLaterAnchor(todo.key);
  }

  function undo() {
    if (!pending || making.current.has(pending.key)) return;
    setProcessed((count) => count - 1);
    setLaterAnchor(pending.previousLaterAnchor);
    setChosen((rows) => rows.filter((key) => key !== pending.key));
    clearHeld(heldStore());
    setPending(null);
  }

  const otherMembers = full ? full.members.filter((member) => member.name !== ownerName) : [];

  return (
    <>
      <header className="peck-masthead peck-sort-masthead">
        <PeckMark className="peck-mark" size={28} />
        <HatchEntry />
        <h1>Sort</h1>
      </header>
      <StatusStrip />
      <main className="peck-page peck-sort-page">
        {state.kind === 'none' && (
          <p role="alert" className="peck-list-notice">
            {noticeFor(listKey)}
          </p>
        )}
        {full &&
          (current ? (
            <OneTodo
              todo={current}
              now={now}
              position={processed + 1}
              total={total}
              members={full.members}
              ownerName={ownerName}
              canGive={otherMembers.length > 0}
              onToday={() => void choose(current, 'today')}
              onLater={() => void choose(current, 'later')}
              onGive={() => setGiving(true)}
              onDrop={() => void choose(current, 'drop')}
              onSkip={() => setSkipped((rows) => [...rows, current.key])}
            />
          ) : (
            <>
              <p className="peck-list-clear">The inbox is clear.</p>
              <a
                className="peck-button"
                href={listPath(listKey)}
                onClick={(event) => {
                  if (!isPlainClick(event)) return;
                  event.preventDefault();
                  void (pending ? flush(pending) : Promise.resolve()).then(() => go(listPath(listKey)));
                }}
              >
                Back to the list
              </a>
            </>
          ))}
        {giving && current && (
          <Sheet title="Give to someone" onClose={() => setGiving(false)}>
            <ChoiceList
              choices={otherMembers.map((member) => ({ id: member.personId, label: member.name, current: false }))}
              onChoose={(id) => {
                setGiving(false);
                void choose(current, 'give', id);
              }}
            />
          </Sheet>
        )}
      </main>
      <div className="peck-undo-region" role="status">
        {pending && (
          <div className="peck-undo">
            <span className="peck-undo-text">{`${pending.what}: ${pending.title}`}</span>
            <button type="button" className="peck-undo-button" onClick={undo}>
              Undo
            </button>
          </div>
        )}
      </div>
    </>
  );
}
