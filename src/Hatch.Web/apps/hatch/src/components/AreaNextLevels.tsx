import { useState } from 'react';
import { Link } from 'react-router-dom';
import { Button } from '@hatch/ui';
import { CapabilityDot } from './CapabilityDot';
import { CapabilityHereForm, Refusal } from './ReadinessCapabilityForms';
import { byLevel, cardsOf, decidedSentence, draftsOf, raiseTo, standing } from '../lib/areaNextLevels';
import type { Decision, DraftCard } from '../lib/areaNextLevels';
import { lookOf } from '../lib/readiness';
import { writeRemoveHere } from '../lib/readinessCapabilities';
import { writeSetGoal } from '../lib/readinessGoal';
import type { LevelLabel, ScaleLevel } from '../lib/readinessLadder';
import { askability, inFlightWords, lowerGoalNote, outcomeLines, previewLine, writeAsk, writeWithdraw } from '../lib/readinessShapingAsk';
import { scopedPath } from '../lib/scope';
import { LOOK_WORDS } from '../lib/trl';
import type { ReadinessArea, ReadinessProject } from '../types';

const DECISION_WORDS: Record<Decision, string> = { kept: 'Kept', edited: 'Edited', dropped: 'Dropped' };

/** One draft: its level, name and look, its statement and how to tell, and where a person may shape the areas, Keep,
    Edit and Drop. A dropped draft is a line saying so. Editing swaps the lines for the capability's own form. */
function DraftCardView({
  card,
  area,
  levels,
  editing,
  busy,
  refusal,
  canShape,
  onKeep,
  onEdit,
  onEdited,
  onCancelEdit,
  onDrop,
}: {
  card: DraftCard;
  area: ReadinessArea;
  levels: ScaleLevel[];
  editing: boolean;
  busy: boolean;
  refusal: string | null;
  canShape: boolean;
  onKeep: () => void;
  onEdit: () => void;
  onEdited: () => Promise<void> | void;
  onCancelEdit: () => void;
  onDrop: () => void;
}) {
  const { capability: cap, decision } = card;

  if (cap === null) {
    return (
      <li className="hatch-next-levels__card hatch-next-levels__card--dropped">
        <div className="hatch-readiness-detail__cap-head">
          <span className="hatch-next-levels__name">{card.shortName}</span>
          <span className="hatch-readiness-detail__cap-pill">{DECISION_WORDS.dropped}</span>
        </div>
      </li>
    );
  }

  const look = lookOf(cap);

  return (
    <li className="hatch-next-levels__card" data-decision={decision ?? undefined}>
      <div className="hatch-readiness-detail__cap-head">
        <CapabilityDot state={look} number={cap.level} aria-hidden="true" />
        <span className="hatch-next-levels__name">{cap.shortName}</span>
        <span className="hatch-readiness-detail__cap-pill">{LOOK_WORDS[look]}</span>
        {decision === null ? (
          <span className="hatch-readiness-detail__cap-draft">Draft</span>
        ) : (
          <span className="hatch-next-levels__decision">{DECISION_WORDS[decision]}</span>
        )}
      </div>
      {editing ? (
        <CapabilityHereForm area={area} levels={levels} capability={cap} onChanged={onEdited} onClose={onCancelEdit} />
      ) : (
        <>
          <p className="hatch-next-levels__statement">{cap.statement}</p>
          <p className="hatch-next-levels__how">
            <span className="text-muted">How to tell: </span>
            {cap.howToTell}
          </p>
          {canShape && (
            <div className="hatch-readiness-cap-presses">
              <Button
                className="hatch-readiness-cap-press"
                aria-label={`Keep: ${cap.shortName}`}
                aria-pressed={decision === 'kept' || decision === 'edited'}
                disabled={busy}
                onClick={onKeep}
              >
                Keep
              </Button>
              <Button className="hatch-readiness-cap-press" aria-label={`Edit: ${cap.shortName}`} disabled={busy} onClick={onEdit}>
                Edit
              </Button>
              <Button className="hatch-readiness-cap-press" aria-label={`Drop: ${cap.shortName}`} disabled={busy} onClick={onDrop}>
                Drop
              </Button>
            </div>
          )}
          {refusal && (
            <p className="text-danger" role="alert">
              {refusal}
            </p>
          )}
        </>
      )}
    </li>
  );
}

/** The part of the page for an ask on its way: whose ticket or what place in line, and Withdraw for a waiting one. */
function InFlight({
  area,
  scopeKeys,
  canShape,
  onChanged,
}: {
  area: ReadinessArea;
  scopeKeys: string[];
  canShape: boolean;
  onChanged: () => Promise<void> | void;
}) {
  const [busy, setBusy] = useState(false);
  const [refusal, setRefusal] = useState<string | null>(null);
  if (!area.shaping) return null;

  const words = inFlightWords(area.shaping);

  async function withdraw() {
    if (busy) return;
    setBusy(true);
    setRefusal(null);
    const refused = await writeWithdraw(area.id);
    if (refused !== null) setRefusal(refused);
    else await onChanged();
    setBusy(false);
  }

  return (
    <section className="hatch-product-page__card">
      <h2 className="hatch-readiness-detail__heading">Being shaped</h2>
      <p>
        {words.issueKey && (
          <>
            <Link className="hatch-readiness-next__key" to={scopedPath(`/issues/${words.issueKey}`, scopeKeys)}>
              {words.issueKey}
            </Link>{' '}
          </>
        )}
        {words.words}
      </p>
      {canShape && area.shaping.state === 'waiting' && (
        <div className="hatch-readiness-cap-presses">
          <Button
            className="hatch-readiness-cap-press"
            aria-label={`Withdraw: ${area.name}`}
            aria-disabled={busy || undefined}
            onClick={() => void withdraw()}
          >
            Withdraw
          </Button>
        </div>
      )}
      <Refusal error={refusal} />
    </section>
  );
}

/** Asking for this one area's next levels: where the drafts would start, what a press does, and the press. */
function Ask({
  area,
  project,
  label,
  onChanged,
}: {
  area: ReadinessArea;
  project: ReadinessProject;
  label: LevelLabel;
  onChanged: () => Promise<void> | void;
}) {
  const [busy, setBusy] = useState(false);
  const [refusal, setRefusal] = useState<string | null>(null);
  const ask = askability(area, label);
  if (ask.kind !== 'askable') return null;

  const note = lowerGoalNote(area, label);
  const preview = previewLine(1, project.shaping);

  async function press() {
    if (busy) return;
    setBusy(true);
    setRefusal(null);
    const answer = await writeAsk(area.projectId, [area.id]);
    if (answer.refusal !== null) setRefusal(answer.refusal);
    else {
      const refused = outcomeLines(answer.outcomes, [area]).refused[0];
      if (refused) setRefusal(refused.why);
      else await onChanged();
    }
    setBusy(false);
  }

  return (
    <section className="hatch-product-page__card">
      <h2 className="hatch-readiness-detail__heading">Ask for the next levels</h2>
      <p className="text-muted">
        A session drafts the levels above {label} {ask.from}. Nothing it writes counts until you raise the goal over it.
      </p>
      {note && <p className="text-muted">{note}</p>}
      {preview && <p>{preview}</p>}
      <div className="hatch-readiness-cap-presses">
        <Button
          variant="primary"
          aria-label={`Shape the next levels: ${area.name}`}
          aria-disabled={busy || undefined}
          onClick={() => void press()}
        >
          {busy ? 'Asking.' : 'Shape the next levels'}
        </Button>
      </div>
      <Refusal error={refusal} />
    </section>
  );
}

/** What a session drafted for one area, read in one place: each draft with its statement and how to tell, to keep, edit
    or drop, then what was decided and the goal that would say yes to it. Where there is none, the ask for them, or the
    ask on its way. The page holds the drafts it found when it opened, so a card stays on screen as it is decided. */
export function AreaNextLevels({
  area,
  project,
  levels,
  label,
  scopeKeys,
  canShape,
  onChanged,
}: {
  area: ReadinessArea;
  project: ReadinessProject;
  levels: ScaleLevel[];
  label: LevelLabel;
  scopeKeys: string[];
  canShape: boolean;
  onChanged: () => Promise<void> | void;
}) {
  const [held] = useState(() => draftsOf(area));
  const [decisions, setDecisions] = useState<ReadonlyMap<number, Decision>>(() => new Map());
  const [editing, setEditing] = useState<number | null>(null);
  const [busyId, setBusyId] = useState<number | null>(null);
  const [refused, setRefused] = useState<{ id: number; why: string } | null>(null);
  const [raising, setRaising] = useState(false);
  const [raised, setRaised] = useState<number | null>(null);
  const [raiseRefusal, setRaiseRefusal] = useState<string | null>(null);

  const ask = askability(area, label);
  const cards = cardsOf(held, area, decisions);
  const decide = (id: number, decision: Decision) => setDecisions((was) => new Map(was).set(id, decision));
  const sentence = decidedSentence(cards, label);
  const raiseLevel = raiseTo(cards, area.goal);
  const alive = standing(cards);

  async function drop(id: number) {
    if (busyId !== null) return;
    setBusyId(id);
    setRefused(null);
    const why = await writeRemoveHere(id);
    if (why !== null) setRefused({ id, why });
    else {
      decide(id, 'dropped');
      await onChanged();
    }
    setBusyId(null);
  }

  async function raise(level: number) {
    if (raising) return;
    setRaising(true);
    setRaiseRefusal(null);
    const why = await writeSetGoal(area.id, level, '');
    if (why !== null) setRaiseRefusal(why);
    else {
      setRaised(level);
      await onChanged();
    }
    setRaising(false);
  }

  return (
    <div className="hatch-product-page__panel hatch-next-levels">
      <InFlight area={area} scopeKeys={scopeKeys} canShape={canShape} onChanged={onChanged} />

      {held.length === 0 && !area.shaping && (
        <p className="text-muted">
          No session has drafted levels for {area.name}.{ask.kind === 'refused' && ` It cannot be asked for: ${ask.why}.`}
        </p>
      )}

      {held.length > 0 && (
        <section className="hatch-product-page__card">
          <h2 className="hatch-readiness-detail__heading">Drafts</h2>
          <p className="text-muted">
            A session wrote these. Keep what is right, edit what is close, drop the rest. Raising the goal over a kept draft is the
            yes: nothing counts until you do.
          </p>
          {byLevel(cards).map((group) => (
            <div key={group.level} className="hatch-next-levels__level">
              <h3 className="hatch-readiness-detail__level-heading">
                {label} {group.level} {levels.find((l) => l.level === group.level)?.name}
              </h3>
              <ul className="hatch-next-levels__cards">
                {group.cards.map((card) => (
                  <DraftCardView
                    key={card.id}
                    card={card}
                    area={area}
                    levels={levels}
                    editing={editing === card.id}
                    busy={busyId !== null}
                    refusal={refused?.id === card.id ? refused.why : null}
                    canShape={canShape}
                    onKeep={() => decide(card.id, 'kept')}
                    onEdit={() => setEditing(card.id)}
                    onEdited={async () => {
                      decide(card.id, 'edited');
                      await onChanged();
                    }}
                    onCancelEdit={() => setEditing(null)}
                    onDrop={() => void drop(card.id)}
                  />
                ))}
              </ul>
            </div>
          ))}
          {canShape && sentence && (
            <div className="hatch-next-levels__foot">
              <p role="status">{sentence}</p>
              {raised !== null ? (
                <p role="status">
                  The goal is now {label} {raised}.
                </p>
              ) : raiseLevel !== null ? (
                <>
                  <p className="text-muted">
                    Raising the goal to {label} {raiseLevel} says yes to what you kept.
                  </p>
                  <div className="hatch-readiness-cap-presses">
                    <Button
                      variant="primary"
                      aria-label={`Raise the goal to ${label} ${raiseLevel}: ${area.name}`}
                      aria-disabled={raising || undefined}
                      onClick={() => void raise(raiseLevel)}
                    >
                      {raising ? 'Raising.' : `Raise the goal to ${label} ${raiseLevel}`}
                    </Button>
                  </div>
                </>
              ) : alive === 0 ? (
                <p className="text-muted">Nothing is left to say yes to.</p>
              ) : null}
              <Refusal error={raiseRefusal} />
            </div>
          )}
        </section>
      )}

      {canShape && alive === 0 && !area.shaping && <Ask area={area} project={project} label={label} onChanged={onChanged} />}
    </div>
  );
}
