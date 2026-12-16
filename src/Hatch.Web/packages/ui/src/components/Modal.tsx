import { createContext, useContext, useEffect, useId, useMemo, useRef } from 'react';
import type { CSSProperties, MutableRefObject, ReactNode, RefObject } from 'react';
import { modalAnswersKey, panelTakesFocus } from './modalFocus';
import { modalViewport } from './modalViewport';
import './Modal.css';

export type ModalWidth = 'default' | 'narrow' | 'wide';

/** The ground the panel is painted on. `card` is the house dialog; `console` is the dark instrument ground the
    palette configurator is drawn for (`--console`, with its `--console-*` siblings). */
export type ModalTone = 'card' | 'console';

export interface ModalProps {
  open: boolean;
  onClose: () => void;
  title: ReactNode;
  children?: ReactNode;
  /** The row that has to stay reachable, drawn under the body rather than in
      it. Given one, the panel stops scrolling and the body scrolls inside it,
      so a dialog ends in its actions however much is above them. Left off, the
      panel is the scroller it has always been. */
  footer?: ReactNode;
  /** The house width every caller gets unless it asks otherwise. `narrow` is
      for a dialog whose content is a reading measure of its own, not the
      house's 720px. `wide` is for a dialog that lays out several things side by side: 1120px at
      most, and the full width of a screen narrower than that. */
  width?: ModalWidth;
  /** `console` paints the panel on `--console` with `--on-console` ink, for a dialog whose content is drawn for
      that ground. Left off, the card it has always been. */
  tone?: ModalTone;
  /** A coloured strip drawn under the title bar, bleeding to the panel's edges. The title bar stays plain on the
      panel's own ground; `bandStyle` paints the strip (a caller sets `--mark-color` and `--mark-ink` on it).
      Left off, the head is the only thing above the body, as it has always been. */
  band?: ReactNode;
  bandStyle?: CSSProperties;
}

/**
 * The dialog. Admin had this as its own component and it moves here whole —
 * escape to close, click the scrim to close, and a panel that wears the card's
 * own class rather than a second copy of a card's paint. It composes that
 * class rather than rendering <Card> because the panel needs a ref and four
 * ARIA attributes on the same element, and a <Card> that forwarded all of
 * those would be a <div> with extra steps.
 *
 * Three things it gained on the way, none of which move a pixel:
 *
 * - **It says it is a dialog.** `role="dialog"`, `aria-modal`, and a
 *   `aria-labelledby` pointing at its own heading. Before this it was a div
 *   with a click handler, and a screen reader had no way to know the page
 *   behind it was inert.
 * - **Focus goes into it when it opens and comes back when it closes.** Admin's
 *   version left focus on whatever button opened it, so a keyboard user pressed
 *   Tab and walked the page *behind* the scrim.
 * - **A child that took focus on open keeps it.** React applies a child's
 *   `autoFocus` at commit, before this component's effect, so the panel steps
 *   in only when focus is not already inside it.
 * - **Escape is bound to the document, not to the window**, so it still fires
 *   from inside an input in the panel.
 * - **It can pin its actions.** `footer` puts a row under the body instead of
 *   in it, and the body becomes the scroller. Before this the only way to keep
 *   a long dialog's buttons on screen was to cap the content by hand against
 *   the panel's chrome, which is a number that is wrong on the next display.
 *
 * - **On a phone it follows the visual viewport while the keyboard is up.**
 *   `dvh` does not shrink for a keyboard, so the sheet would stay taller than
 *   the space above it and slide its top off screen when the phone pans. An
 *   effect sets three custom properties on the overlay from `visualViewport`;
 *   unset, the stylesheet's own values apply and nothing moves.
 *
 * It is deliberately not a full focus trap. That wants either `<dialog>`'s
 * top-layer behaviour or a well-tested library, and picking between those is a
 * bigger decision than this phase gets to make. Focus starts inside and
 * returns; the rest is listed in the plan.
 *
 * The title stays an <h3>. Under the page's <h1> that skips a level, which is
 * a known outline gap this phase inherited rather than caused: lifting it to
 * <h2> would move it from 18px to 22px, and Phase 4 may not change type a
 * designer has not chosen.
 *
 * `onClose` is read from a ref rather than named in the open effect's
 * dependencies, so a caller that passes a new arrow on every render (an
 * inline `() => setOpen(false)`) does not re-run the effect and re-steal
 * focus on every parent re-render — a 30s board poll, or an optimistic
 * repaint. Only `open` flipping should touch focus.
 *
 * Escape acts only when this panel is the *last* `[aria-modal="true"]` in the
 * document. Dialogs here are not portalled, so a dialog stacked over another
 * (the close-subtree offer drawn over the issue peek) sits later in the DOM
 * at the same z-index and paints on top — and both panels' `keydown`
 * listeners fire on the same event before either close commits, so without
 * this check one Escape would close both.
 *
 * The Escape it acts on is `preventDefault`ed, so a handler behind the dialog
 * that steps aside for `defaultPrevented` does so whichever listener runs first.
 *
 * The opener is recorded during render, not in the effect: by the time the
 * effect runs an `autoFocus` child has already taken focus, and the effect
 * would record that child rather than the button that opened the dialog. The
 * ref write is safe under StrictMode's double render, since the second pass
 * finds `wasOpenRef` already set. A server render has no `document` and no effect,
 * so it records nothing.
 *
 * Inside a `ModalRow` it draws only its panel: the row has the one overlay, and what
 * answers Escape, and where focus goes when this one closes, are the row's to say
 * (see `ModalRow`). Alone it is everything above.
 */
export function Modal({ open, onClose, title, children, footer, width = 'default', tone = 'card', band, bandStyle }: ModalProps) {
  const titleId = useId();
  const row = useContext(RowContext);
  const panelRef = useRef<HTMLDivElement>(null);
  const overlayRef = useRef<HTMLDivElement>(null);
  const openerRef = useRef<Element | null>(null);
  const onCloseRef = useRef(onClose);
  onCloseRef.current = onClose;

  const wasOpenRef = useRef(false);
  if (!row && open && !wasOpenRef.current && typeof document !== 'undefined') openerRef.current = document.activeElement;
  wasOpenRef.current = open;

  useEffect(() => {
    if (!open) return;

    // The panel itself, rather than the first control in it: a dialog that
    // lands on "Delete" is a dialog that deletes on Enter. A child that took
    // focus on open (an `autoFocus` field) keeps it.
    const panel = panelRef.current;
    if (panel && panelTakesFocus(panel, document.activeElement)) panel.focus();

    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key !== 'Escape' || answered.has(e)) return;
      const panels = [...document.querySelectorAll('[aria-modal="true"]')];
      if (!modalAnswersKey(panels, document.activeElement, panelRef.current)) return;
      // One Escape closes one dialog. React commits the close in a microtask, which a real keypress
      // runs between two dialogs' listeners, and the one left would then be the answer to the same key.
      answered.add(e);
      // Marks the key as taken, for a listener on the page behind that looks at
      // `defaultPrevented`: React closes this panel in a microtask, which a real
      // keypress runs between listeners, so `[aria-modal]` alone may be gone by then.
      e.preventDefault();
      onCloseRef.current();
    };
    document.addEventListener('keydown', onKeyDown);

    return () => {
      document.removeEventListener('keydown', onKeyDown);
      if (row) {
        // A dialog left in the row takes focus from a closed one, unless focus is already somewhere
        // that is not gone with it; the last to close gives it back to where the row was opened from.
        const left = row.rowRef.current?.querySelectorAll<HTMLElement>('[aria-modal="true"]');
        if (left && left.length > 0) {
          const active = document.activeElement;
          if (!active || active === document.body || !document.contains(active)) left[left.length - 1].focus();
          return;
        }
      }
      const opener = row ? row.openerRef.current : openerRef.current;
      if (opener instanceof HTMLElement && document.contains(opener)) opener.focus();
    };
  }, [open, row]);

  useOverlayViewport(overlayRef, open && !row);

  if (!open) return null;

  const framed = Boolean(footer);

  const head = (
    <div className="hatch-modal__head">
      <h3 id={titleId}>{title}</h3>
      <button type="button" className="hatch-modal__close" onClick={onClose} aria-label="Close">
        ✕
      </button>
    </div>
  );

  const panel = (
    <div
      ref={panelRef}
      role="dialog"
      aria-modal="true"
      aria-labelledby={titleId}
      tabIndex={-1}
      className={`hatch-card hatch-modal__panel${framed ? ' hatch-modal__panel--framed' : ''}${width === 'narrow' ? ' hatch-modal__panel--narrow' : ''}${width === 'wide' ? ' hatch-modal__panel--wide' : ''}${tone === 'console' ? ' hatch-modal__panel--console' : ''}${row ? ' hatch-modal__panel--in-row' : ''}`}
    >
      {head}
      {band ? (
        <div className="hatch-modal__band" style={bandStyle}>
          {band}
        </div>
      ) : null}
      {framed ? (
        <>
          <div className="hatch-modal__body">{children}</div>
          <div className="hatch-modal__foot">{footer}</div>
        </>
      ) : (
        children
      )}
    </div>
  );

  if (row) return panel;

  return (
    <div
      ref={overlayRef}
      className="hatch-modal__overlay"
      onClick={(e) => {
        if (e.target === e.currentTarget) onClose();
      }}
    >
      {panel}
    </div>
  );
}

/** What a `Modal` inside a `ModalRow` reads: the row itself, to find the dialogs that are left, and the
    element focus is given back to when the last one closes. */
interface RowContextValue {
  rowRef: RefObject<HTMLDivElement | null>;
  openerRef: MutableRefObject<Element | null>;
}

const RowContext = createContext<RowContextValue | null>(null);

/** The Escapes a dialog has answered, so that no second dialog answers the same one. */
const answered = new WeakSet<Event>();

/** Sets the overlay's three viewport properties from `visualViewport` while `active`, imperatively rather
    than as state, so a pan does not re-render the dialog's children. Scoped to this overlay, so stacked
    dialogs do not share a root variable. */
function useOverlayViewport(overlayRef: RefObject<HTMLDivElement | null>, active: boolean) {
  useEffect(() => {
    if (!active) return;
    const vv = typeof window === 'undefined' ? undefined : window.visualViewport;
    const overlay = overlayRef.current;
    if (!vv || !overlay) return;

    const sync = () => {
      const box = modalViewport({
        innerHeight: window.innerHeight,
        height: vv.height,
        offsetTop: vv.offsetTop,
        scale: vv.scale,
      });
      if (box) {
        overlay.style.setProperty('--hatch-modal-top', `${box.top}px`);
        overlay.style.setProperty('--hatch-modal-bottom', `${box.bottom}px`);
        overlay.style.setProperty('--hatch-modal-height', `${box.height}px`);
      } else {
        overlay.style.removeProperty('--hatch-modal-top');
        overlay.style.removeProperty('--hatch-modal-bottom');
        overlay.style.removeProperty('--hatch-modal-height');
      }
    };

    sync();
    vv.addEventListener('resize', sync);
    vv.addEventListener('scroll', sync);
    return () => {
      vv.removeEventListener('resize', sync);
      vv.removeEventListener('scroll', sync);
    };
  }, [active, overlayRef]);
}

export interface ModalRowProps {
  /** Whether any dialog in the row is open. Closed, nothing is drawn, but the children stay mounted
      where they are, so a dialog's own state survives it. */
  open: boolean;
  /** Called for a click on the scrim, outside every dialog. Left off, a click there does nothing:
      the caller passes it only while closing on a stray click is safe, which is not while several
      drafts sit side by side. */
  onScrimClick?: () => void;
  /** Drawn last in the row, beside the last dialog and after it in the tab order. */
  after?: ReactNode;
  /** `Modal`s. Each draws only its panel. */
  children?: ReactNode;
}

/**
 * Several dialogs side by side on one scrim.
 *
 * One overlay and one row on it, so the scrim is one layer however many dialogs are open: a scrim
 * for each would stack, go near black, and take the clicks meant for the dialog under it. The
 * dialogs share the row's width equally, none wider than a lone dialog is, and the row scrolls
 * sideways rather than squeeze one below a workable width. A `Modal` inside it finds the row by
 * context, and answers Escape by `modalAnswersKey`: the one with focus, else the last.
 *
 * The overlay is always in the tree, `hidden` while no dialog is open, so the children keep their
 * place and a closed dialog keeps what was typed in it. Only the open one wears the overlay's
 * class, so everything that asks whether a dialog is up still reads it from that class.
 *
 * The opener is recorded as the row goes from none open to one, for the same reason `Modal`
 * records its own during render: an `autoFocus` child has taken focus by the time an effect runs.
 */
export function ModalRow({ open, onScrimClick, after, children }: ModalRowProps) {
  const overlayRef = useRef<HTMLDivElement>(null);
  const rowRef = useRef<HTMLDivElement>(null);
  const openerRef = useRef<Element | null>(null);

  const wasOpenRef = useRef(false);
  if (open && !wasOpenRef.current && typeof document !== 'undefined') openerRef.current = document.activeElement;
  wasOpenRef.current = open;

  const value = useMemo(() => ({ rowRef, openerRef }), []);
  useOverlayViewport(overlayRef, open);

  return (
    <RowContext.Provider value={value}>
      <div
        ref={overlayRef}
        className={open ? 'hatch-modal__overlay' : undefined}
        hidden={!open}
        onClick={(e) => {
          if (e.target === e.currentTarget || e.target === rowRef.current) onScrimClick?.();
        }}
      >
        <div ref={rowRef} className={open ? 'hatch-modal__row' : undefined} data-modal-row={open ? '' : undefined}>
          {children}
          {open ? after : null}
        </div>
      </div>
    </RowContext.Provider>
  );
}
