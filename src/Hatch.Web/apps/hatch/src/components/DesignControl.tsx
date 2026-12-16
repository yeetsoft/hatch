import { useEffect, useId, useRef, useState } from 'react';
import type { KeyboardEvent as ReactKeyboardEvent, MouseEvent as ReactMouseEvent } from 'react';
import type { AssigneeDirectory } from '../types';

/** The band's two steps, in the order they are drawn. */
const STEPS: { on: boolean; word: string; title: string }[] = [
  { on: false, word: 'No', title: 'No design - this is broken down as it stands' },
  { on: true, word: 'Yes', title: 'Design - a design session runs before this is broken down' },
];

/** The band's one button per step, the current one marked and disabled.
    `landing` is true when the band opened from the keyboard, which puts focus
    on the current button. */
export function DesignBand({
  design,
  landing,
  onPick,
}: {
  design: boolean;
  landing: boolean;
  onPick: (on: boolean) => void;
}) {
  const here = useRef<HTMLButtonElement>(null);

  useEffect(() => {
    if (landing) here.current?.focus();
    // Once, on mount: a focus request is for the moment the band opens, not
    // for every re-render while it stays open.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  return (
    <div className="hatch-design-steps" role="group" aria-label="Set design">
      {STEPS.map((step) => {
        const current = step.on === design;
        return (
          <button
            key={step.word}
            ref={current ? here : undefined}
            type="button"
            className={`hatch-design-step${step.on ? ' on' : ''}${current ? ' here' : ''}`}
            title={step.title}
            aria-pressed={current}
            disabled={current}
            onClick={() => onPick(step.on)}
          >
            {step.word}
          </button>
        );
      })}
    </div>
  );
}

/**
 * The design pill, and the band it opens onto: whether a person marked this
 * issue for a design session before it is broken down.
 *
 * Drawn the same shape as `HumanWorkControl` - a pill that at rest wears the
 * value (`Design` when on, `No design` when off) and, pressed, opens a band
 * with a `No` and a `Yes`, the current one marked and disabled. Two steps
 * rather than a table of them, so a keyboard open puts focus on the current
 * button and there is no landing-focus table.
 *
 * A press folds the band, returns focus to the pill, and only then calls
 * `onChange`. Escape is handled on the pill and the band, stopping
 * propagation before it reaches Modal's document listener.
 *
 * Presentational and fetching nothing: a refusal lands in the page's own
 * error line in the server's own words.
 */
export function DesignControl({
  issueKey,
  design,
  directory,
  busy = false,
  size = 'md',
  onChange,
}: {
  issueKey: string;
  design: boolean;
  /** Everybody who could own an issue, and who the caller is. Null while it is
      still loading. */
  directory: AssigneeDirectory | null;
  /** A press is already out: the pill stays where it is and stops answering. */
  busy?: boolean;
  /** `lg` is the issue page's status bar, drawn the size of its status pill. */
  size?: 'md' | 'lg';
  onChange: (on: boolean) => void;
}) {
  const [open, setOpen] = useState(false);
  const [landing, setLanding] = useState(false);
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
    setLanding(event.detail === 0);
    // Safari does not focus a button a pointer presses, so Escape would reach
    // neither the pill nor the band. Put focus on the pill ourselves.
    event.currentTarget.focus();
    setOpen(true);
  };

  const handleChange = (on: boolean) => {
    fold();
    onChange(on);
  };

  const word = design ? 'Design' : 'No design';

  /* `kind === 'person'`: the write is closed to an API key, so a key holding
     this page would be offered a press that could only be refused. It still
     gets the state, drawn as a word rather than as a dead button. */
  if (directory?.me?.kind !== 'person') {
    return <span className={`hatch-design-said${design ? ' on' : ''}`}>{word}</span>;
  }

  const label = `Design: ${design ? 'on' : 'off'}. Set ${issueKey}'s design mark`;

  return (
    <>
      <button
        ref={buttonRef}
        type="button"
        className={`hatch-design-pill hatch-design-pill-press${size === 'lg' ? ' hatch-design-pill-lg' : ''}${design ? ' on' : ''}`}
        aria-expanded={open}
        aria-controls={bandId}
        aria-busy={busy}
        aria-label={label}
        title={label}
        disabled={busy}
        onClick={onTriggerClick}
        onKeyDown={onEscape}
      >
        {word}
        <svg className="hatch-design-pill-caret" viewBox="0 0 12 12" width="12" height="12" aria-hidden="true">
          <path d="M2.5 4.5 6 8l3.5-3.5" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" />
        </svg>
      </button>

      {open && (
        <div id={bandId} className={`hatch-design-band${design ? ' on' : ''}`} onKeyDown={onEscape}>
          <span className="hatch-status-bar-label">Set design</span>
          <DesignBand design={design} landing={landing} onPick={handleChange} />
        </div>
      )}
    </>
  );
}
