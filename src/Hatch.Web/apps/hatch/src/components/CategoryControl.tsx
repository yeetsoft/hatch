import { useEffect, useId, useRef, useState } from 'react';
import type { KeyboardEvent as ReactKeyboardEvent, MouseEvent as ReactMouseEvent } from 'react';
import { CATEGORIES, categoryStep } from '../lib/category';
import type { Category } from '../lib/category';
import { priorityLandingFocus } from '../lib/priority';

/** What this file and its importers import the type from. */
export type { Category };

/** The band's one button per category, each carrying its word and, under it,
    what it says - a light never rests on colour alone. The category the
    ticket holds (`current`) is the marked, disabled step. */
export function CategoryBand({
  current,
  landing,
  onPick,
}: {
  current: Category;
  landing: Category | null | undefined;
  onPick: (category: Category) => void;
}) {
  const buttons = useRef(new Map<Category, HTMLButtonElement>());

  useEffect(() => {
    if (landing == null) return;
    buttons.current.get(landing)?.focus();
    // Once, on mount: a focus request is for the moment the band opens, not
    // for every re-render while it stays open.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  return (
    <div className="hatch-category-steps" role="group" aria-label="Set category">
      {CATEGORIES.map((category) => {
        const here = category.name === current;
        return (
          <button
            key={category.name}
            ref={(el) => {
              if (el) buttons.current.set(category.name, el);
              else buttons.current.delete(category.name);
            }}
            type="button"
            className={`hatch-category-step ${category.class}${here ? ' here' : ''}`}
            aria-pressed={here}
            disabled={here}
            onClick={() => onPick(category.name)}
          >
            <span className="hatch-category-step-word">
              <span aria-hidden="true">
                {category.glyph}
                {' '}
              </span>
              {category.word}
            </span>
            <span className="hatch-category-step-says">{category.says}</span>
          </button>
        );
      })}
    </div>
  );
}

/**
 * The category pill, and the band it opens onto: whether a ticket is a feature,
 * a bug or neither, drawn the same shape as `TitleLevelControl` - one press
 * names exactly the category it sets. Green feature, red bug, grey none.
 *
 * Nothing is inherited here: the pill wears the ticket's own category and the
 * band marks it. A person who may edit the ticket may press it, and so may a
 * key, since the API lets both - there is no read-only state.
 *
 * A press folds the band, returns focus to the pill, and only then calls
 * `onChange`. Escape is handled on the pill and the band, stopping propagation
 * before it reaches Modal's document listener.
 *
 * Presentational and fetching nothing: a refusal lands in the page's own error
 * line in the server's own words.
 */
export function CategoryControl({
  issueKey,
  category,
  busy = false,
  size = 'md',
  label: named,
  onChange,
}: {
  issueKey: string;
  /** The ticket's own category - what the pill wears and the band marks. */
  category: Category;
  /** A press is already out: the pill stays where it is and stops answering. */
  busy?: boolean;
  /** `lg` is the issue page's status bar, drawn the size of its status pill. */
  size?: 'md' | 'lg';
  /** What follows "Category: <word>." in the pill's accessible name, for a
      pill that is not setting `issueKey`'s own category. Defaults to "Set
      <key>'s category". */
  label?: string;
  onChange: (category: Category) => void;
}) {
  const [open, setOpen] = useState(false);
  const [landing, setLanding] = useState<Category | null | undefined>(undefined);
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
    setLanding(event.detail === 0 ? priorityLandingFocus(CATEGORIES, category) : undefined);
    // Safari does not focus a button a pointer presses, so Escape would reach
    // neither the pill nor the band. Put focus on the pill ourselves.
    event.currentTarget.focus();
    setOpen(true);
  };

  const handleChange = (next: Category) => {
    fold();
    onChange(next);
  };

  const effective = categoryStep(category);
  const label = `Category: ${effective.word}. ${named ?? `Set ${issueKey}'s category`}`;

  return (
    <>
      <button
        ref={buttonRef}
        type="button"
        className={`hatch-category-pill hatch-category-pill-press${size === 'lg' ? ' hatch-category-pill-lg' : ''} ${effective.class}`}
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
        <svg className="hatch-category-pill-caret" viewBox="0 0 12 12" width="12" height="12" aria-hidden="true">
          <path d="M2.5 4.5 6 8l3.5-3.5" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" />
        </svg>
      </button>

      {open && (
        <div id={bandId} className={`hatch-category-band ${effective.class}`} onKeyDown={onEscape}>
          <span className="hatch-status-bar-label">Set category</span>
          <CategoryBand current={category} landing={landing} onPick={handleChange} />
        </div>
      )}
    </>
  );
}
