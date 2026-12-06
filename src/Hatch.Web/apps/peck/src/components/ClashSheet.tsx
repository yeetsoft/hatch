import { useEffect, useState, useSyncExternalStore } from 'react';
import { keep } from '../keep';
import type { KeptList, ShownList, TodoFull } from '../keep';
import type { ClashField } from '../keep/changes';
import type { Decision } from '../keep/pickTimer';
import { questionsFrom, type People, type Question } from '../lib/clashQuestions';
import { clashHeading } from '../lib/clashWords';
import type { Titles } from '../lib/describeChange';
import { drawField } from '../lib/fieldValue';
import { formatTime } from '../lib/formatTime';
import { narrowTo } from '../lib/needsYou';

export type ClashActions = {
  decide(asideId: string, field: ClashField, keep: 'mine' | 'theirs'): void;
  undo(): void;
  resend(asideId: string): void;
  discard(asideId: string): void;
  copy(text: string): void;
};

const isDecided = (decided: Decision | null, question: Question) =>
  decided !== null && question.kind === 'clash' && decided.asideId === question.asideId && decided.field === question.field;

function Clash({ question, decided, actions, zone }: { question: Extract<Question, { kind: 'clash' }>; decided: Decision | null; actions: ClashActions; zone?: string }) {
  const { asideId, field } = question;
  const theirs = question.by ?? 'Someone';

  return (
    <section className="peck-clash">
      <h3>{clashHeading(field, question.by)}</h3>
      {question.todo !== null && <p className="peck-clash-todo">{question.todo}</p>}
      {isDecided(decided, question) ? (
        <div className="peck-clash-kept" role="status">
          <p>{decided!.keep === 'mine' ? 'Kept yours.' : 'Kept theirs.'}</p>
          <button type="button" className="peck-clash-button" onClick={actions.undo}>
            Undo
          </button>
        </div>
      ) : (
        <div className="peck-clash-cards">
          <button type="button" className="peck-clash-card" onClick={() => actions.decide(asideId, field, 'mine')}>
            <span className="peck-clash-whose">
              Yours · <span className="peck-count">{formatTime(question.madeAt, zone)}</span>, offline
            </span>
            <span className="peck-clash-value">{drawField(field, question.sent, zone)}</span>
          </button>
          <button type="button" className="peck-clash-card" onClick={() => actions.decide(asideId, field, 'theirs')}>
            <span className="peck-clash-whose">
              {theirs}’s{question.at !== null && !Number.isNaN(question.at) && (
                <>
                  {' '}
                  · <span className="peck-count">{formatTime(question.at, zone)}</span>
                </>
              )}
            </span>
            <span className="peck-clash-value">{drawField(field, question.now, zone)}</span>
          </button>
        </div>
      )}
    </section>
  );
}

function Refusal({ question, actions }: { question: Extract<Question, { kind: 'refused' }>; actions: ClashActions }) {
  const [copied, setCopied] = useState(false);
  const { text } = question;

  return (
    <section className="peck-clash">
      <h3>Hatch would not take this</h3>
      <p className="peck-clash-todo">{question.line}</p>
      <p className="peck-clash-reason">{question.reason}</p>
      <div className="peck-clash-buttons">
        <button type="button" className="peck-clash-button" onClick={() => actions.resend(question.asideId)}>
          Resend
        </button>
        <button type="button" className="peck-clash-button" onClick={() => actions.discard(question.asideId)}>
          Discard
        </button>
        {text !== null && (
          <button
            type="button"
            className="peck-clash-button"
            onClick={() => {
              actions.copy(text);
              setCopied(true);
            }}
          >
            {copied ? 'Copied' : 'Copy'}
          </button>
        )}
      </div>
    </section>
  );
}

/** The first question, with how many are behind it. Nothing but a quiet line where there are none. */
export function ClashQuestions({
  questions,
  decided,
  actions,
  zone,
}: {
  questions: readonly Question[];
  decided: Decision | null;
  actions: ClashActions;
  zone?: string;
}) {
  const [first, ...rest] = questions;
  if (!first) return <p>Nothing needs you now.</p>;

  return (
    <>
      {rest.length > 0 && (
        <p className="peck-clash-left">
          <span className="peck-count">{rest.length}</span> left
        </p>
      )}
      {first.kind === 'clash' ? (
        <Clash key={`${first.asideId}:${first.field}`} question={first} decided={decided} actions={actions} zone={zone} />
      ) : (
        <Refusal key={first.asideId} question={first} actions={actions} />
      )}
    </>
  );
}

/**
 * Each todo's title. Hatch's own, as last kept, where the phone has it: the
 * title with the person's own change laid over it would only say what the
 * "Yours" card says. A todo made here, which Hatch does not have yet, takes the
 * one it is shown with.
 */
function titlesOf(shown: readonly ShownList[], kept: readonly KeptList[]): Titles {
  const of = (lists: readonly { full: { open: readonly TodoFull[]; closed: readonly TodoFull[] } }[]) =>
    lists.flatMap((list) => [...list.full.open, ...list.full.closed].map((todo) => [todo.key, todo.title] as const));
  return new Map([...of(shown), ...of(kept)]);
}

/** Every member's name by their person id, for a hand-off Hatch names by id alone. */
function peopleOf(shown: readonly ShownList[], kept: readonly KeptList[]): People {
  return new Map([...shown, ...kept].flatMap((list) => list.full.members.map((member) => [member.personId, member.name] as const)));
}

const actions: ClashActions = {
  decide: (asideId, field, side) => keep.decide(asideId, field, side),
  undo: () => keep.undoDecision(),
  resend: (asideId) => void keep.resendAside(asideId).catch(() => {}),
  discard: (asideId) => void keep.discardAside(asideId).catch(() => {}),
  copy: (text) => void globalThis.navigator?.clipboard?.writeText(text).catch(() => {}),
};

/**
 * What needs the person, asked one question at a time. Read when the sheet
 * opens and again whenever the phone's copy or queue moves under it. Given the
 * names a todo goes by, and a field, only the clashes over that field of that
 * todo: the screen a todo's own page opens from its Needs you.
 */
export function ClashSheet({ todo, field }: { todo?: readonly string[]; field?: ClashField } = {}) {
  const version = useSyncExternalStore(keep.subscribe, keep.version, () => 0);
  const decided = useSyncExternalStore(keep.subscribeDecision, keep.decided, () => null);
  const [questions, setQuestions] = useState<Question[]>([]);
  const names = todo?.join('\n');

  useEffect(() => {
    let live = true;
    void (async () => {
      try {
        const [aside, shown, kept] = await Promise.all([keep.readAside(), keep.shownLists(), keep.readLists()]);
        const all = questionsFrom(aside, titlesOf(shown, kept), undefined, peopleOf(shown, kept));
        if (live) setQuestions(names === undefined ? all : narrowTo(all, names.split('\n'), field));
      } catch {
        // The phone's own storage failing is HA-3061's to tell.
      }
    })();
    return () => {
      live = false;
    };
  }, [version, names, field]);

  return <ClashQuestions questions={questions} decided={decided} actions={actions} />;
}
