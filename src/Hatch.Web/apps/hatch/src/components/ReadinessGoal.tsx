import { useState } from 'react';
import { Link } from 'react-router-dom';
import { Button, Field, Modal } from '@hatch/ui';
import { StagePill } from './AmbitionHeader';
import { CapabilityDot } from './CapabilityDot';
import { FormGroup, LevelField, Refusal } from './ReadinessCapabilityForms';
import { useWrite } from '../lib/useWrite';
import type { Changed } from './ReadinessCapabilityForms';
import { lookOf } from '../lib/readiness';
import { verdictWords } from '../lib/readinessDetail';
import {
  BOARD_AS,
  boardSentence,
  climbLine,
  NOTHING_TO_SLOT,
  SLOT_WAITS,
  gapSentence,
  goalDay,
  goalLevels,
  goalState,
  nextGoalLevel,
  noGoalSentence,
  nothingWrittenSentence,
  slotFilesSentence,
  slotPlan,
  writeClearGoal,
  writeSetGoal,
  writeSlotGoal,
} from '../lib/readinessGoal';
import { goalLine, goalStateWords, workWords } from '../lib/readinessPrint';
import type { LevelLabel, ScaleLevel } from '../lib/readinessLadder';
import { IN_FLIGHT } from '../lib/readinessSentence';
import { scopedPath } from '../lib/scope';
import { LOOK_WORDS } from '../lib/trl';
import type { AmbitionStage, ReadinessArea, ReadinessCapability, ReadinessGap, ReadinessGoal as Goal } from '../types';

/** The level and day a person sets, in place of the Goal part's own lines. It opens on the goal's own level when it is
    changed and on the level above the area's when it is set, and the day is optional. A refusal shows under it and
    leaves what was typed. */
export function GoalForm({
  area,
  levels,
  goal,
  startLevel,
  onChanged,
  onClose,
}: {
  area: ReadinessArea;
  levels: readonly ScaleLevel[];
  goal: Goal | null;
  startLevel: number;
  onChanged: Changed;
  onClose: () => void;
}) {
  const [level, setLevel] = useState(String(startLevel));
  const [by, setBy] = useState(goal?.by ?? '');
  const { busy, error, run } = useWrite(async () => {
    await onChanged();
    onClose();
  });

  return (
    <FormGroup label={`${goal ? 'Change the goal' : 'Set a goal'}: ${area.name}`} onCancel={onClose}>
      <LevelField levels={goalLevels(levels, area)} value={level} of={`goal of ${area.name}`} disabled={busy} autoFocus onChange={setLevel} />
      <Field label="By (optional)">
        <input
          type="date"
          value={by}
          disabled={busy}
          onChange={(e) => setBy(e.target.value)}
          aria-label={`Goal date, optional: ${area.name}`}
        />
      </Field>
      <div className="hatch-readiness-cap-form__presses">
        <Button
          variant="primary"
          loading={busy}
          aria-label={`Save the goal: ${area.name}`}
          onClick={() => void run(() => writeSetGoal(area.id, Number(level), by))}
        >
          Save
        </Button>
        <Button disabled={busy} aria-label={`Cancel the goal: ${area.name}`} onClick={onClose}>
          Cancel
        </Button>
      </div>
      <Refusal error={error} />
    </FormGroup>
  );
}

/** One capability in the gap: its numbered dot, name, look, and what is behind it - the epics serving it with how far
    along they are, else the ambition it belongs to, else the last verdict. On paper it is the look in words and the work
    behind it; the team's file adds the keys as text, the client's never reads one. */
function GapItem({
  gap,
  cap,
  scopeKeys,
  now,
  paper,
}: {
  gap: ReadinessGap;
  cap: ReadinessCapability | undefined;
  scopeKeys: string[];
  now: Date;
  paper?: 'client' | 'team';
}) {
  const look = cap ? lookOf(cap) : 'not-started';

  if (paper) {
    /* The epics serving it, else the ambition it belongs to. */
    const keys = paper === 'team' && cap ? (cap.servedBy.length > 0 ? cap.servedBy.map((epic) => epic.key).join(', ') : cap.ambitionKey) : null;

    return (
      <li className="hatch-readiness-goal__gap-item">
        <CapabilityDot state={look} number={gap.level} aria-hidden="true" />
        <div>
          <span className="hatch-readiness-goal__gap-name">{gap.shortName}</span>
          <span className="hatch-readiness-goal__gap-look">
            {LOOK_WORDS[look]} · {workWords(cap?.stage ?? gap.stage)}
            {keys !== null && <> · {keys}</>}
          </span>
        </div>
      </li>
    );
  }

  const behind = (() => {
    if (!cap) return null;
    if (cap.servedBy.length > 0) {
      const phrase = IN_FLIGHT[cap.stage];
      return (
        <>
          {cap.servedBy.map((epic, i) => (
            <span key={epic.key}>
              {i > 0 && ', '}
              <Link to={scopedPath(`/issues/${epic.key}`, scopeKeys)}>{epic.key}</Link>
            </span>
          ))}
          {phrase ? ` ${phrase}` : ''}
        </>
      );
    }
    if (cap.ambitionKey !== null) {
      return (
        <>
          driven by <Link to={scopedPath(`/issues/${cap.ambitionKey}`, scopeKeys)}>{cap.ambitionTitle ?? cap.ambitionKey}</Link>
        </>
      );
    }
    return verdictWords(cap.newestVerdict, now);
  })();

  return (
    <li className="hatch-readiness-goal__gap-item">
      <CapabilityDot state={look} number={gap.level} aria-hidden="true" />
      <div>
        <span className="hatch-readiness-goal__gap-name">{gap.shortName}</span>
        <span className="hatch-readiness-goal__gap-look">
          {LOOK_WORDS[look]}
          {behind !== null && <> · {behind}</>}
        </span>
      </div>
    </li>
  );
}

/** What the dialog says: what filing the gap does, the capabilities it carries, those that stay where they are, and what
    happens next. Drawn apart from the dialog so it renders on its own. */
export function SlotBody({
  area,
  projectKey,
  scopeKeys,
  now,
  error,
}: {
  area: ReadinessArea;
  projectKey?: string;
  scopeKeys: string[];
  now: Date;
  error: string | null;
}) {
  const plan = slotPlan(area);
  const capsById = new Map(area.capabilities.map((cap) => [cap.id, cap]));
  const rows = (gaps: ReadinessGap[]) => (
    <ul className="hatch-readiness-goal__gap-list">
      {gaps.map((gap) => (
        <GapItem key={gap.capabilityId} gap={gap} cap={capsById.get(gap.capabilityId)} scopeKeys={scopeKeys} now={now} />
      ))}
    </ul>
  );

  return (
    <div className="hatch-readiness-slot">
      <p>{slotFilesSentence(plan, projectKey)}</p>
      <h4 className="hatch-readiness-slot__heading">It carries</h4>
      {rows(plan.carries)}
      {plan.staying.length > 0 && (
        <>
          <h4 className="hatch-readiness-slot__heading">Staying where it is</h4>
          {rows(plan.staying)}
        </>
      )}
      <p className="hatch-readiness-slot__waits">{SLOT_WAITS}</p>
      <Refusal error={error} />
    </div>
  );
}

/** Puts an area's gap on the board: the dialog that says what it will file, with Cancel and File the ambition. File
    files once, reads the page again and closes; a refusal shows in the body and leaves the dialog open. */
export function SlotDialog({
  area,
  projectKey,
  scopeKeys,
  now,
  onChanged,
  onClose,
}: {
  area: ReadinessArea;
  projectKey?: string;
  scopeKeys: string[];
  now: Date;
  onChanged: Changed;
  onClose: () => void;
}) {
  const { busy, error, run } = useWrite(async () => {
    await onChanged();
    onClose();
  });

  return (
    <Modal
      open
      onClose={busy ? () => undefined : onClose}
      title="Put this gap on the board?"
      footer={
        <div className="hatch-readiness-slot__foot">
          <Button disabled={busy} aria-label={`Cancel putting on the board: ${area.name}`} onClick={onClose}>
            Cancel
          </Button>
          <Button variant="primary" loading={busy} aria-label={`File the ambition: ${area.name}`} onClick={() => void run(() => writeSlotGoal(area.id))}>
            File the ambition
          </Button>
        </div>
      }
    >
      <SlotBody area={area} projectKey={projectKey} scopeKeys={scopeKeys} now={now} error={error} />
    </Modal>
  );
}

/**
 * An open area's Goal part: whether it has a goal and how far it stands from it, drawn for everyone. A person who may
 * shape the areas (`shape`) also gets the presses: Set a goal, Change, Set the next and Clear, each named for its area.
 * Clear does not ask - the area's history keeps the goal it cleared.
 */
export function ReadinessGoal({
  paper,
  ...props
}: {
  area: ReadinessArea;
  levels: readonly ScaleLevel[];
  /** What a level is called: *Level* where the project has a ladder. */
  label?: LevelLabel;
  scopeKeys: string[];
  now: Date;
  /** Left off, the part draws no press. Reads the page again once a write has gone through. */
  onChanged?: Changed;
  /** The area's project key, for the dialog's words about the board. */
  projectKey?: string;
  /** Drawn for paper, written for the client or for the team: the goal in words, with no pill, link or press. */
  paper?: 'client' | 'team';
  /** On paper, what heads the block: the area's name, with the area above it first. */
  title?: string;
}) {
  if (paper) return <PaperGoal area={props.area} label={props.label} scopeKeys={props.scopeKeys} now={props.now} paper={paper} title={props.title} />;

  return <LiveGoal {...props} />;
}

/** An area's goal as the file for the client or the team has it: a block of words. The goal's line - its level, its
    name and its day - then where it stands; under an unmet goal, each capability in the gap; and where nothing is
    written at the goal's level or above, the page's own sentence. The team's block ends where the goal is on the
    board. An area with no goal has no block. */
function PaperGoal({
  area,
  label = 'TRL',
  scopeKeys,
  now,
  paper,
  title,
}: {
  area: ReadinessArea;
  label?: LevelLabel;
  scopeKeys: string[];
  now: Date;
  paper: 'client' | 'team';
  title?: string;
}) {
  const goal = area.goal ?? null;
  if (goal === null) return null;

  const met = goalState(goal) === 'met';
  const words = goalStateWords(goal);
  const capsById = new Map(area.capabilities.map((cap) => [cap.id, cap]));

  return (
    <div className="hatch-readiness-goal hatch-readiness-goal--paper">
      <h3 className="hatch-readiness-goal__area">{title ?? area.name}</h3>
      <p className="hatch-readiness-goal__head">
        <strong className="hatch-readiness-goal__level">{goalLine(goal, label)}</strong>
        {words !== null && (
          <>
            {' · '}
            <span className={met ? 'hatch-readiness-goal__met' : 'hatch-readiness-goal__past'}>{words}</span>
          </>
        )}
      </p>
      {!met && goal.gap.length > 0 && (
        <ul className="hatch-readiness-goal__gap-list">
          {goal.gap.map((gap) => (
            <GapItem key={gap.capabilityId} gap={gap} cap={capsById.get(gap.capabilityId)} scopeKeys={scopeKeys} now={now} paper={paper} />
          ))}
        </ul>
      )}
      {!met && goal.nothingWritten && <p className="hatch-readiness-goal__nothing">{nothingWrittenSentence(goal, label)}</p>}
      {!met && paper === 'team' && goal.board && <p className="hatch-readiness-goal__board">{boardSentence(goal.board)}</p>}
    </div>
  );
}

function LiveGoal({
  area,
  levels,
  label = 'TRL',
  scopeKeys,
  now,
  onChanged,
  projectKey,
}: {
  area: ReadinessArea;
  levels: readonly ScaleLevel[];
  label?: LevelLabel;
  scopeKeys: string[];
  now: Date;
  onChanged?: Changed;
  projectKey?: string;
}) {
  const [slotting, setSlotting] = useState(false);
  const [form, setForm] = useState<'set' | 'change' | 'next' | null>(null);
  /* The press that opened the last form, which takes focus back as it is drawn again. */
  const [last, setLast] = useState<'set' | 'change' | 'next' | null>(null);
  const clear = useWrite(async () => {
    await onChanged?.();
  });

  const goal = area.goal ?? null;
  const next = nextGoalLevel(area);
  const close = () => setForm(null);
  const start = (which: 'set' | 'change' | 'next') => {
    setForm(which);
    setLast(which);
  };

  const capsById = new Map(area.capabilities.map((cap) => [cap.id, cap]));
  const press = 'hatch-readiness-cap-press';
  const carries = slotPlan(area).carries.length;
  /* An open climb files its own work, so the gap is not put on the board by hand beside it. */
  const climbing = area.climb?.open === true;
  const line = climbLine(area, label);
  const climb = line && (
    <p className="hatch-readiness-goal__climb">
      {line.lead}
      {line.keys.map((key, i) => (
        <span key={key}>
          {i === 0 ? ' ' : ', '}
          <Link to={scopedPath(`/issues/${key}`, scopeKeys)}>{key}</Link>
        </span>
      ))}
      {line.keys.length > 0 && '.'}
    </p>
  );

  const presses = (which: ('set' | 'slot' | 'change' | 'next' | 'clear')[]) => {
    if (onChanged === undefined) return null;

    return (
      <div className="hatch-readiness-cap-presses">
        {which.includes('set') && next !== null && (
          <Button className={press} autoFocus={last === 'set'} aria-label={`Set a goal: ${area.name}`} onClick={() => start('set')}>
            Set a goal
          </Button>
        )}
        {which.includes('slot') && carries > 0 && !climbing && (
          <Button className={press} aria-label={`Put on the board: ${area.name}`} onClick={() => setSlotting(true)}>
            Put on the board
          </Button>
        )}
        {which.includes('change') && (
          <Button className={press} autoFocus={last === 'change'} aria-label={`Change the goal: ${area.name}`} onClick={() => start('change')}>
            Change
          </Button>
        )}
        {which.includes('next') && next !== null && (
          <Button className={press} autoFocus={last === 'next'} aria-label={`Set the next goal: ${area.name}`} onClick={() => start('next')}>
            Set the next
          </Button>
        )}
        {which.includes('clear') && (
          <Button
            className={press}
            loading={clear.busy}
            aria-label={`Clear the goal: ${area.name}`}
            onClick={() => void clear.run(() => writeClearGoal(area.id))}
          >
            Clear
          </Button>
        )}
      </div>
    );
  };

  let body;

  if (onChanged !== undefined && form !== null) {
    const startLevel = form === 'change' && goal ? goal.level : (next ?? goal?.level ?? 1);
    body = <GoalForm area={area} levels={levels} goal={form === 'change' ? goal : null} startLevel={startLevel} onChanged={onChanged} onClose={close} />;
  } else if (goal === null) {
    body = (
      <>
        <p className="hatch-readiness-goal__none">
          {noGoalSentence(area, label)}
          {next === null && ' There is nothing left to aim at.'}
        </p>
        {climb}
        {presses(['set'])}
      </>
    );
  } else {
    const state = goalState(goal);

    body = (
      <>
        <p className="hatch-readiness-goal__head">
          <strong className="hatch-readiness-goal__level">{label} {goal.level}</strong>
          <span>{goal.levelName}</span>
          {goal.by !== null && <span className="hatch-readiness-goal__by">by {goalDay(goal.by, true)}</span>}
          {state === 'past' && <span className="hatch-readiness-goal__past">past its date</span>}
          {state === 'met' && <span className="hatch-readiness-goal__met">Met</span>}
        </p>
        {state !== 'met' && goal.board && (
          <p className="hatch-readiness-goal__board">
            {BOARD_AS}{' '}
            <Link to={scopedPath(`/issues/${goal.board.key}`, scopeKeys)}>{goal.board.key}</Link>
            {goal.board.title !== '' && <span className="hatch-readiness-goal__board-title"> {goal.board.title}</span>}{' '}
            <StagePill stage={goal.board.stage as AmbitionStage} />
          </p>
        )}
        {climb}
        {state !== 'met' && (
          <>
            <p className="hatch-readiness-goal__gap">{gapSentence(area.level ?? 0, goal, label)}</p>
            {goal.gap.length > 0 && (
              <ul className="hatch-readiness-goal__gap-list">
                {goal.gap.map((gap) => (
                  <GapItem key={gap.capabilityId} gap={gap} cap={capsById.get(gap.capabilityId)} scopeKeys={scopeKeys} now={now} />
                ))}
              </ul>
            )}
            {goal.gap.length > 0 && goal.gap.every((gap) => gap.covered === true) && <p className="hatch-readiness-goal__covered">{NOTHING_TO_SLOT}</p>}
            {goal.nothingWritten && <p className="hatch-readiness-goal__nothing">{nothingWrittenSentence(goal, label)}</p>}
          </>
        )}
        {presses(state === 'met' ? ['next', 'clear'] : ['slot', 'change', 'clear'])}
      </>
    );
  }

  return (
    <div className="hatch-readiness-goal">
      <h3 className="hatch-readiness-detail__heading">Goal</h3>
      <div className="hatch-readiness-goal__card">
        {body}
        <Refusal error={clear.error} />
      </div>
      {slotting && onChanged !== undefined && (
        <SlotDialog area={area} projectKey={projectKey} scopeKeys={scopeKeys} now={now} onChanged={onChanged} onClose={() => setSlotting(false)} />
      )}
    </div>
  );
}
