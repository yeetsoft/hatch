import { useEffect, useId, useRef, useState } from 'react';
import type { KeyboardEvent as ReactKeyboardEvent, MouseEvent as ReactMouseEvent } from 'react';
import { STAND_IN_WORDS, TITLE_LEVELS, titleLevelStep } from '../lib/titleLevel';
import type { TitleLevel } from '../lib/titleLevel';
import { priorityLandingFocus } from '../lib/priority';
import type { AssigneeDirectory } from '../types';

/** What this file and its importers import the type from. */
export type { TitleLevel };

/** The band's one button per level, each carrying its word and, under it, what
    a session may do at that level - a light never rests on colour alone. The
    level the issue holds (`current`) is the marked, disabled step. Where the
    title is a stand-in and the level is not locked, a line says the board made
    it up and a session may still replace it. */
export function TitleLevelBand({
  current,
  standIn,
  landing,
  onPick,
}: {
  current: TitleLevel;
  /** The title is one the board composed itself and nobody has retitled since. */
  standIn: boolean;
  landing: TitleLevel | null | undefined;
  onPick: (level: TitleLevel) => void;
}) {
  const buttons = useRef(new Map<TitleLevel, HTMLButtonElement>());

  useEffect(() => {
    if (landing == null) return;
    buttons.current.get(landing)?.focus();
    // Once, on mount: a focus request is for the moment the band opens, not
    // for every re-render while it stays open.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  return (
    <>
      <div className="hatch-titlelevel-steps" role="group" aria-label="Set title level">
        {TITLE_LEVELS.map((level) => {
          const here = level.name === current;
          return (
            <button
              key={level.name}
              ref={(el) => {
                if (el) buttons.current.set(level.name, el);
                else buttons.current.delete(level.name);
              }}
              type="button"
              className={`hatch-titlelevel-step ${level.class}${here ? ' here' : ''}`}
              aria-pressed={here}
              disabled={here}
              onClick={() => onPick(level.name)}
            >
              <span className="hatch-titlelevel-step-word">
                <span aria-hidden="true">
                  {level.glyph}
                  {' '}
                </span>
                {level.word}
              </span>
              <span className="hatch-titlelevel-step-allows">{level.allows}</span>
            </button>
          );
        })}
      </div>
      {standIn && current !== 'locked' && <p className="hatch-titlelevel-standin">{STAND_IN_WORDS}</p>}
    </>
  );
}

/**
 * The title-level pill, and the band it opens onto: how far a session may
 * change this issue's title, drawn the same shape as `LocalModelControl` - one
 * press names exactly the level it sets. Green rewrite, yellow tidy, red locked.
 *
 * Nothing is inherited, so unlike its sibling there is no `*From` and no
 * inherit wording: the pill wears the issue's own level and the band marks it.
 * Any person who may edit the issue may set it, so there is no approver lock.
 *
 * A press folds the band, returns focus to the pill, and only then calls
 * `onChange`. Escape is handled on the pill and the band, stopping propagation
 * before it reaches Modal's document listener.
 *
 * Presentational and fetching nothing: a refusal lands in the page's own error
 * line in the server's own words.
 */
export function TitleLevelControl({
  issueKey,
  titleLevel,
  titleStandIn = false,
  directory,
  busy = false,
  size = 'md',
  label: named,
  onChange,
}: {
  issueKey: string;
  /** The issue's own level - what the pill wears and the band marks. */
  titleLevel: TitleLevel;
  /** The title is a stand-in the board made up. */
  titleStandIn?: boolean;
  /** Everybody who could own an issue, and who the caller is. Null while it is
      still loading. */
  directory: AssigneeDirectory | null;
  /** A press is already out: the pill stays where it is and stops answering. */
  busy?: boolean;
  /** `lg` is the issue page's status bar, drawn the size of its status pill. */
  size?: 'md' | 'lg';
  /** What follows "Title level: <word>." in the pill's accessible name, for a
      pill that is not setting `issueKey`'s own title level. Defaults to "Set
      <key>'s title level". */
  label?: string;
  onChange: (level: TitleLevel) => void;
}) {
  const [open, setOpen] = useState(false);
  const [landing, setLanding] = useState<TitleLevel | null | undefined>(undefined);
  const bandId = useId();
  const buttonRef = useRef<HTMLButtonElement>(null);

  const fold = () => {
    setOpen(false);
    buttonRef.current?.focus();
  };

  const onEscape = (event: ReactKeyboardEvent) => {
    if (event.key !== 'Escape' || !open) return;
    // Stops the native event at the root before Modal's document listener
    // sees it, so Escape closes only this band.
    event.stopPropagation();
    fold();
  };

  const onTriggerClick = (event: ReactMouseEvent<HTMLButtonElement>) => {
    if (open) {
      fold();
      return;
    }
    // detail is 0 for a keyboard-initiated click (Enter, Space), which is the
    // one case that should land focus inside the band.
    setLanding(event.detail === 0 ? priorityLandingFocus(TITLE_LEVELS, titleLevel) : undefined);
    // Safari does not focus a button a pointer presses, so Escape would reach
    // neither the pill nor the band. Put focus on the pill ourselves.
    event.currentTarget.focus();
    setOpen(true);
  };

  const handleChange = (level: TitleLevel) => {
    fold();
    onChange(level);
  };

  const effective = titleLevelStep(titleLevel);

  /* `kind === 'person'`: a key holding this page is shown the state, drawn as a
     word rather than as a dead button. */
  if (directory?.me?.kind !== 'person') {
    return <span className={`hatch-titlelevel-said ${effective.class}`}>{effective.word}</span>;
  }

  const label = `Title level: ${effective.word}. ${named ?? `Set ${issueKey}'s title level`}`;

  return (
    <>
      <button
        ref={buttonRef}
        type="button"
        className={`hatch-titlelevel-pill hatch-titlelevel-pill-press${size === 'lg' ? ' hatch-titlelevel-pill-lg' : ''} ${effective.class}`}
        aria-expanded={open}
        aria-controls={bandId}
        aria-busy={busy}
        aria-label={label}
        title={label}
        disabled={busy}
        onClick={onTriggerClick}
        onKeyDown={onEscape}
      >
        <span aria-hidden="true">
          {effective.glyph}
          {' '}
        </span>
        {effective.word}
        <svg className="hatch-titlelevel-pill-caret" viewBox="0 0 12 12" width="12" height="12" aria-hidden="true">
          <path d="M2.5 4.5 6 8l3.5-3.5" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" />
        </svg>
      </button>

      {open && (
        <div id={bandId} className={`hatch-titlelevel-band ${effective.class}`} onKeyDown={onEscape}>
          <span className="hatch-status-bar-label">Set title level</span>
          <TitleLevelBand current={titleLevel} standIn={titleStandIn} landing={landing} onPick={handleChange} />
        </div>
      )}
    </>
  );
}
