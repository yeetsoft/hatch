/* The Modal's focus rule, with no React and no DOM in it so a node test can
   drive it with stub objects.

   When a dialog opens, its panel takes focus - unless something inside it
   already has it. React applies a child's `autoFocus` at commit, before the
   Modal's effect runs, so by then `active` is that child: the panel stepping in
   would take focus off a field that asked for it. */

export function panelTakesFocus(panel: { contains(n: unknown): boolean }, active: unknown): boolean {
  if (active === null || active === undefined) return true;
  if (active === panel) return true;
  return !panel.contains(active);
}

/** What `modalAnswersKey` needs of a dialog panel: the two DOM questions it asks, so a node test can
    hand it stubs. `closest` is asked for the row (`[data-modal-row]`) the panel sits in, if any. */
export interface ModalPanel {
  contains(n: unknown): boolean;
  closest(selector: string): unknown;
}

/** The selector for a row of dialogs on one scrim - see `ModalRow`. */
export const MODAL_ROW_SELECTOR = '[data-modal-row]';

/**
 * Whether `mine` is the dialog that answers a key pressed now: Escape, or a filing chord.
 *
 * `panels` is every `[aria-modal="true"]` in the document, in document order. Only the topmost
 * layer answers: the last panel's row, or that panel alone when it is in none, so a dialog drawn
 * over a row answers before it. In a row, the panel holding focus answers; with focus in none of
 * them - on the button beside them, or nowhere - the last one does. One answerer, so one key
 * closes one dialog and files one issue.
 */
export function modalAnswersKey(panels: ModalPanel[], active: unknown, mine: ModalPanel | null | undefined): boolean {
  if (!mine || panels.length === 0) return false;

  const layerOf = (panel: ModalPanel) => panel.closest(MODAL_ROW_SELECTOR) ?? panel;
  const top = layerOf(panels[panels.length - 1]);
  const layer = panels.filter((panel) => layerOf(panel) === top);
  const holder = layer.find((panel) => panel.contains(active));
  return (holder ?? layer[layer.length - 1]) === mine;
}
