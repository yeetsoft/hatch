import { useEffect, useId, useRef, useState } from 'react';
import type { KeyboardEvent as ReactKeyboardEvent, MouseEvent as ReactMouseEvent } from 'react';
import { PRIORITY_LEVELS, PRIORITY_OWN_LEVELS, priorityLandingFocus } from '../lib/priority';
import type { Priority, PriorityLevel, PriorityOwn } from '../lib/priority';
import type { AssigneeDirectory } from '../types';

/** What this file and its importers have always imported it from. */
export type { Priority, PriorityOwn };

const LEVELS = PRIORITY_LEVELS;
const NORMAL = LEVELS.find((level) => level.name === 'normal')!;
const levelOf = (name: Priority): PriorityLevel => LEVELS.find((level) => level.name === name) ?? NORMAL;

/** The band's one button per step - `StatusSteps` in miniature, so the issue
    page and the peek can never disagree about what is offered. The own setting
    (`current`) is the marked, disabled step, Inherit included: Normal is a
    level of its own and is never drawn as the inherited one. `levels` is what
    to draw - the seven steps, or the six where nothing is above to inherit
    from. */
export function PriorityBand({
  levels,
  current,
  landing,
  onPick,
}: {
  levels: readonly PriorityLevel[];
  current: PriorityOwn;
  landing: PriorityOwn | null | undefined;
  onPick: (level: PriorityOwn) => void;
}) {
  const buttons = useRef(new Map<PriorityOwn, HTMLButtonElement>());

  useEffect(() => {
    if (landing == null) return;
    buttons.current.get(landing)?.focus();
    // Once, on mount: a focus request is for the moment the band opens, not
    // for every re-render while it stays open.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  return (
    <div className="hatch-priority-steps" role="group" aria-label="Set priority">
      {levels.map((level) => {
        const here = level.name === current;
        return (
          <button
            key={level.name}
            ref={(el) => {
              if (el) buttons.current.set(level.name, el);
              else buttons.current.delete(level.name);
            }}
            type="button"
            className={`hatch-priority-step${level.class ? ` ${level.class}` : ''}${here ? ' here' : ''}`}
            title={level.title}
            aria-pressed={here}
            disabled={here}
            onClick={() => onPick(level.name)}
          >
            {level.glyph && (
              <span aria-hidden="true">
                {level.glyph}
                {' '}
              </span>
            )}
            {level.word}
          </button>
        );
      })}
    </div>
  );
}

/**
 * The priority pill, and the band it opens onto: one press names exactly the
 * level it sets, replacing `ExpediteControl`'s cycle - see that file's history
 * for why a control whose state and whose action are different words gets
 * pressed twice.
 *
 * Shaped after `StatusPicker`: a pill that at rest wears the effective level
 * (`priority`) and, pressed, opens a band holding one step per level, Inherit
 * first where `inheritable`,
 * the issue's own setting (`priorityOwn`) marked. `open` and `landing` are its
 * only state, so the caller mounting this fresh per issue (`key={card.key}`
 * on the peek) always starts folded.
 *
 * A press folds the band, returns focus to the pill, and only then calls
 * `onChange` - so the repaint the caller triggers never fights a band still
 * reading a stale level. Escape is handled on the pill and the band, stopping
 * propagation before it reaches Modal's document listener, the same as
 * `StatusPicker`.
 *
 * Presentational and fetching nothing: the page loads the directory once
 * beside its other reads and hands it down, so a refusal lands in the page's
 * own error line in the server's own words and this never has an opinion
 * about whether a press worked.
 */
export function PriorityControl({
  issueKey,
  priority,
  priorityOwn,
  priorityFrom,
  passedOver = null,
  directory,
  busy = false,
  size = 'md',
  inheritable = true,
  onChange,
}: {
  issueKey: string;
  /** The level in effect - what the pill wears. */
  priority: Priority;
  /** This issue's own setting - the step the band marks as current. Inherit
      is a setting, not a level: `priority` is what it resolved to. */
  priorityOwn: PriorityOwn;
  /** The ancestor the effective level came from, or null when it is this
      issue's own, or normal. */
  priorityFrom: string | null;
  /** The sentence for a level that came from an ancestor and is not drawn as
      `priorityFrom` - not honoured here, or from outside the reader's scope - from
      `inheritedSentences`. Said only where `priorityFrom` is not. */
  passedOver?: string | null;
  /** Everybody who could own an issue, and who the caller is. Null while it is
      still loading. */
  directory: AssigneeDirectory | null;
  /** A press is already out: the pill stays where it is and stops answering. */
  busy?: boolean;
  /** `lg` is the issue page's status bar, drawn the size of its status pill;
      `md` is the peek's and the forms'. */
  size?: 'md' | 'lg';
  /** Whether the band draws an Inherit step. False for a form that files a
      ticket with no parent, where there is nothing to inherit from. */
  inheritable?: boolean;
  onChange: (priority: PriorityOwn) => void;
}) {
  const [open, setOpen] = useState(false);
  const [landing, setLanding] = useState<PriorityOwn | null | undefined>(undefined);
  const bandId = useId();
  const buttonRef = useRef<HTMLButtonElement>(null);

  const fold = () => {
    setOpen(false);
    buttonRef.current?.focus();
  };

  const onEscape = (event: ReactKeyboardEvent) => {
    if (event.key !== 'Escape' || !open) return;
    // Stops the native event at the root before Modal's document listener
    // sees it, so Escape closes only this band and not the peek behind it.
    event.stopPropagation();
    fold();
  };

  const onTriggerClick = (event: ReactMouseEvent<HTMLButtonElement>) => {
    if (open) {
      fold();
      return;
    }
    // detail is 0 for a keyboard-initiated click (Enter, Space), which is the
    // one case that should land focus inside the band. A pointer click
    // gets focus on the pill from the line below.
    setLanding(event.detail === 0 ? priorityLandingFocus(levels, priorityOwn) : undefined);
    // Safari does not focus a button a pointer presses, so Escape would reach
    // neither the pill nor the band. Put focus on the pill ourselves.
    event.currentTarget.focus();
    setOpen(true);
  };

  const handleChange = (level: PriorityOwn) => {
    fold();
    onChange(level);
  };

  const effective = levelOf(priority);
  const levels = inheritable ? PRIORITY_OWN_LEVELS : LEVELS;

  /* `kind === 'person'` as well as "somebody is here": the write is closed to
     an API key, so a key holding this page would be offered a press that
     could only be refused. It still gets the state, drawn as a word rather
     than as a dead button - an agent reading this page is entitled to know
     why its ticket was reached first, and a control it cannot use is not how
     to tell it. */
  if (directory?.me?.kind !== 'person') {
    return (
      <span className={`hatch-priority-said${effective.class ? ` ${effective.class}` : ''}`}>
        {effective.word}
        {priorityFrom ? ` · inherited from ${priorityFrom}` : ''}
        {!priorityFrom && passedOver ? ` · ${passedOver}` : ''}
      </span>
    );
  }

  const label = `Priority: ${effective.word}${priorityFrom ? `, inherited from ${priorityFrom}` : ''}${!priorityFrom && passedOver ? `, ${passedOver}` : ''}. Set ${issueKey}'s priority`;

  return (
    <>
      <button
        ref={buttonRef}
        type="button"
        className={`hatch-priority-pill hatch-priority-pill-press${size === 'lg' ? ' hatch-priority-pill-lg' : ''}${effective.class ? ` ${effective.class}` : ''}`}
        aria-expanded={open}
        aria-controls={bandId}
        aria-busy={busy}
        aria-label={label}
        title={label}
        disabled={busy}
        onClick={onTriggerClick}
        onKeyDown={onEscape}
      >
        {effective.glyph && (
          <span aria-hidden="true">
            {effective.glyph}
            {' '}
          </span>
        )}
        {effective.word}
        <svg className="hatch-priority-pill-caret" viewBox="0 0 12 12" width="12" height="12" aria-hidden="true">
          <path d="M2.5 4.5 6 8l3.5-3.5" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" />
        </svg>
      </button>

      {open && (
        <div
          id={bandId}
          className={`hatch-priority-band${effective.class ? ` ${effective.class}` : ''}`}
          onKeyDown={onEscape}
        >
          <span className="hatch-status-bar-label">Set priority</span>
          <PriorityBand
            levels={levels}
            current={priorityOwn}
            landing={landing}
            onPick={handleChange}
          />
        </div>
      )}
    </>
  );
}
