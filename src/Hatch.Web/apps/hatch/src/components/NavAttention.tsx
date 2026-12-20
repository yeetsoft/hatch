import { useEffect, useRef } from 'react';
import { attentionDotTone, attentionLabel, attentionTone, closesOnPress } from '../lib/attention';
import { useAttentionContext } from '../lib/useAttentionContext';
import { useBarFold } from '../lib/useBarFold';
import { useAttentionNow } from '../lib/useAttentionNow';
import { AttentionPanel } from './AttentionPanel';
import { Robot } from './Robot';

/**
 * Whether the loop is waiting on a person, at the right end of the bar.
 *
 * Quiet while it is not: muted ink, no fill, no border, a glyph and one word.
 * Loud the moment it is: the glyph lights, and one count pill per non-empty
 * section appears. On the desk it measures the same in both states, because a
 * widget that grew when something arrived would shove the battery leftwards
 * and move the bar out from under the cursor.
 *
 * `compact` is the small form: the robot alone in a square, with no word and no
 * pills, and one dot at its top right while anything waits, coloured by the
 * worst thing (`attentionDotTone`). The accessible name is the same full
 * sentence either way, so nothing is lost to a reader that cannot see the dot.
 * It is a prop of its own, set by the caller, rather than a phone rule in the
 * stylesheet, so that the bar can fold it as a step of its own.
 *
 * While the robot is folded into the gear (the bar's last fold step), there is no
 * button: only the container and the panel are drawn, and the gear's attention
 * row opens it (`attentionOpen`, lib/useBarFold.ts). The gear's panel is hidden
 * once a row is pressed, taking the focus with it, so the container takes the
 * focus itself when it opens that way, and Escape gives it to the gear's trigger.
 *
 * Never returns null. Unlike the battery - which draws nothing on an install
 * with no Claude token, because there is no such thing as its answer there -
 * "nothing is waiting" is an answer worth drawing, and it is most of the time.
 *
 * A dropdown rather than `@hatch/ui`'s Modal: the panel is a short list of
 * links anchored to the thing that opened it, and a modal's overlay would dim
 * the board behind a list of links back into it.
 */
export function NavAttention({ compact = false }: { compact?: boolean }) {
  const { attention, reload } = useAttentionContext();
  const { robotFolded, attentionOpen: open, setAttentionOpen: setOpen } = useBarFold();
  const now = useAttentionNow(open);
  const container = useRef<HTMLDivElement>(null);

  const tone = attentionTone(attention);
  const label = attentionLabel(attention);
  const reviews = attention?.reviews.length ?? 0;
  const questions = attention?.questions.length ?? 0;
  const exhausted = attention?.exhaustedRunners?.length ?? 0;
  const trunkBuilds = attention?.trunkBuilds?.length ?? 0;
  const deadlocked = attention?.deadlocked?.length ?? 0;
  // The desk's one dot is the runner out of usage, which is always danger.
  const dotTone = compact ? attentionDotTone(attention) : exhausted > 0 ? 'danger' : null;

  /* A pointer outside it closes it. Clicking a non-focusable area of the page
     fires no blur at all, which is why this exists as well as the focusout
     below - the same pair IssuePicker uses. */
  useEffect(() => {
    if (!open) return;
    const outside = (e: PointerEvent) => {
      if (!container.current?.contains(e.target as Node)) setOpen(false);
    };
    document.addEventListener('pointerdown', outside);
    return () => document.removeEventListener('pointerdown', outside);
  }, [open, setOpen]);

  /* Opened from the gear's row, the focus was on a row that has just been
     hidden. The container (tabIndex -1) takes it, so Tab goes on through the
     panel and a blur out of it closes it, as it does from the button. */
  useEffect(() => {
    if (open && robotFolded) container.current?.focus();
  }, [open, robotFolded]);

  return (
    <div
      className={robotFolded ? 'hatch-attention hatch-attention--folded' : 'hatch-attention'}
      ref={container}
      tabIndex={robotFolded ? -1 : undefined}
      /* React's onBlur is focusout, so it bubbles: Tab out of the last link in
         the panel moves focus onward natively and the panel goes with it, with
         no Tab handling and no preventDefault anywhere near it. */
      onBlur={(e) => {
        if (!e.currentTarget.contains(e.relatedTarget)) setOpen(false);
      }}
      /* A row followed closes it, as `Menu.Item` does: nothing else would, since
         the link is inside the container (no outside press) and keeps focus (no
         blur), and on a phone the panel would sit over the page it just loaded.
         One handler here rather than a callback through every row. The click
         is not stopped, so the link navigates as it was going to. */
      onClick={(e) => {
        const link = (e.target as Element).closest('.hatch-attention-panel a');
        if (closesOnPress(link as HTMLAnchorElement | null, e.nativeEvent)) setOpen(false);
      }}
      onKeyDown={(e) => {
        if (e.key !== 'Escape' || !open) return;
        e.preventDefault();
        setOpen(false);
        // Back to what opened it, rather than nowhere: Escape from inside a
        // list of links should not cost somebody their place in the page.
        // Folded, that is the gear: the row it was opened from is hidden.
        const opener = robotFolded
          ? container.current?.closest('header')?.querySelector<HTMLElement>('.hatch-topbar__side--end .hatch-menu__trigger')
          : container.current?.querySelector('button');
        opener?.focus();
      }}
    >
      {!robotFolded && (
        <button
          type="button"
          className={`hatch-attention-control hatch-attention-${tone}${compact ? ' hatch-attention-compact' : ''}`}
          onClick={() => setOpen(!open)}
          title={label}
          aria-label={label}
          aria-haspopup="true"
          aria-expanded={open}
        >
          <span className="hatch-attention-glyph-wrap">
            <Robot lit={tone === 'asking'} className="hatch-attention-glyph" />
            {/* A dot, not a pill: it is not a count of anything, so it never
                changes the control's width - only the accessible name above does
                that, with a phrase of its own. On the desk it is the runner out
                of usage; compact draws it for whatever waits. */}
            {dotTone !== null && (
              <span className={`hatch-attention-dot hatch-attention-dot-${dotTone}`} aria-hidden="true" />
            )}
          </span>

          {!compact &&
            (tone === 'rest' ? (
              <span className="hatch-attention-word">Clear</span>
            ) : (
              <span className="hatch-attention-pills">
                {/* A digit in each pill, not a dot: the loud state has to be
                    legible without colour, and the accessible name above says the
                    same thing in words. A pill per non-empty section, so an empty
                    half takes no room rather than showing a zero. */}
                {trunkBuilds > 0 && <span className="hatch-attention-pill hatch-attention-pill-trunk">{trunkBuilds}</span>}
                {deadlocked > 0 && (
                  <span className="hatch-attention-pill hatch-attention-pill-deadlocked">{deadlocked}</span>
                )}
                {questions > 0 && <span className="hatch-attention-pill hatch-attention-pill-question">{questions}</span>}
                {reviews > 0 && <span className="hatch-attention-pill hatch-attention-pill-review">{reviews}</span>}
              </span>
            ))}
        </button>
      )}

      {open && <AttentionPanel attention={attention} now={now} reload={reload} />}
    </div>
  );
}
