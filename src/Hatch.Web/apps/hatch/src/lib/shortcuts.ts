/* The keyboard, as functions of plain data - no DOM, so they are tested in
   node like the rest of lib/. */

interface KeyChord {
  key: string;
  metaKey: boolean;
  ctrlKey: boolean;
  shiftKey: boolean;
  altKey: boolean;
}

/**
 * Whether this keystroke is Undo: `z` with Meta or Ctrl, and neither Shift nor
 * Alt (⇧⌘Z and Ctrl+Shift+Z are Redo, which nothing here answers).
 *
 * Either modifier is accepted on every platform, so nothing has to sniff which
 * one it is on: a Mac sends ⌘Z, and Windows and Linux send Ctrl+Z.
 */
export function isUndoShortcut(e: KeyChord): boolean {
  return (e.key === 'z' || e.key === 'Z') && (e.metaKey || e.ctrlKey) && !e.shiftKey && !e.altKey;
}

/**
 * Whether this keystroke is the browser's print chord: `p` with Meta or Ctrl,
 * and neither Shift nor Alt (⇧⌘P is the command palette in editors, and nothing
 * here answers it).
 *
 * Either modifier is accepted on every platform, as for Undo. `P` is accepted
 * because Caps Lock sends it.
 */
export function isPrintShortcut(e: KeyChord): boolean {
  return (e.key === 'p' || e.key === 'P') && (e.metaKey || e.ctrlKey) && !e.shiftKey && !e.altKey;
}

/**
 * Which press of the New issue dialog this keystroke is: Enter with Meta or
 * Ctrl held and no Alt is **File it**, and with Shift as well it is **File and
 * open**. Anything else is neither.
 *
 * Either of Meta and Ctrl is accepted on every platform, as for Undo.
 */
export function fileChord(e: KeyChord): 'file' | 'open' | null {
  if (e.key !== 'Enter' || !(e.metaKey || e.ctrlKey) || e.altKey) return null;
  return e.shiftKey ? 'open' : 'file';
}

/** Whether the platform the browser reports is a Mac (or an iPhone or iPad). */
export function isMacPlatform(platform: string): boolean {
  return /mac|iphone|ipad/i.test(platform);
}

/**
 * Whether this keystroke is Ctrl held without Meta on a Mac. There Ctrl+P is
 * the text field's own "caret up a line", so a field keeps it.
 */
export function isMacCaretChord(e: KeyChord, platform: string): boolean {
  return isMacPlatform(platform) && e.ctrlKey && !e.metaKey;
}

/**
 * Whether this keystroke opens the console: `/`, with none of Meta, Ctrl or Alt
 * held - those are the browser's and the platform's, and Ctrl+/ in particular is
 * somebody else's shortcut in most editors.
 *
 * Shift is allowed, because some layouts need it to type a slash. `?` arrives
 * as its own key and is `isHelpShortcut`, not this.
 */
export function isGoToShortcut(e: KeyChord): boolean {
  return e.key === '/' && !e.metaKey && !e.ctrlKey && !e.altKey;
}

/**
 * Whether this keystroke opens the console on its help list: `?`, with none of
 * Meta, Ctrl or Alt held, for the reason `isGoToShortcut` gives.
 *
 * Shift is allowed, since most layouts need it to type a `?`.
 */
export function isHelpShortcut(e: KeyChord): boolean {
  return e.key === '?' && !e.metaKey && !e.ctrlKey && !e.altKey;
}

/**
 * Whether this keystroke is Enter with any of Shift, Ctrl, Alt or Meta held: the
 * chord that opens the console's row in another tab, the way the same key held
 * on a link does. Any one is enough, so no platform has to be sniffed.
 */
export function isNewTabShortcut(e: KeyChord): boolean {
  return e.key === 'Enter' && (e.shiftKey || e.ctrlKey || e.altKey || e.metaKey);
}

/**
 * Whether this keystroke opens the New issue dialog: `c`, with none of Meta,
 * Ctrl or Alt held, so Ctrl+C and Cmd+C still copy.
 *
 * `C` is accepted because Caps Lock sends it, and so does Shift.
 */
export function isNewIssueShortcut(e: KeyChord): boolean {
  return (e.key === 'c' || e.key === 'C') && !e.metaKey && !e.ctrlKey && !e.altKey;
}

/**
 * Whether this keystroke is a bare Escape: none of Meta, Ctrl, Alt or Shift held,
 * which are somebody else's chords.
 */
export function isEscapeShortcut(e: KeyChord): boolean {
  return e.key === 'Escape' && !e.metaKey && !e.ctrlKey && !e.altKey && !e.shiftKey;
}

/** The input types that are a control rather than somewhere to type. */
const NOT_TEXT = new Set(['button', 'checkbox', 'color', 'file', 'image', 'radio', 'range', 'reset', 'submit']);

/**
 * Whether typing lands here, which is where Undo already means something: the
 * field's own text undo, which the board must not take from it.
 */
export function isTypingTarget(
  el: { tagName: string; isContentEditable?: boolean; type?: string; editContext?: unknown } | null,
): boolean {
  if (!el) return false;
  if (el.isContentEditable) return true;
  // Chromium's EditContext: Monaco focuses a plain div with one attached, which is neither
  // contenteditable nor :read-write, yet is where the keystrokes land.
  if (el.editContext) return true;

  const tag = el.tagName.toLowerCase();
  if (tag === 'textarea' || tag === 'select') return true;
  return tag === 'input' && !NOT_TEXT.has((el.type ?? 'text').toLowerCase());
}

/** What to call the shortcut on the operator's platform. Pass
    `navigator.userAgentData?.platform ?? navigator.platform`. */
export function undoShortcutLabel(platform: string): string {
  return /mac|iphone|ipad/i.test(platform) ? '⌘Z' : 'Ctrl+Z';
}

/** The platform the browser reports, or empty where there is no browser. */
export function currentPlatform(): string {
  if (typeof navigator === 'undefined') return '';
  const nav = navigator as Navigator & { userAgentData?: { platform?: string } };
  return nav.userAgentData?.platform ?? nav.platform ?? '';
}

/** What to call the post chord (Ctrl+Enter, Cmd+Enter on a Mac) on the
    operator's platform. Same input as `undoShortcutLabel`. */
export function postShortcutLabel(platform: string): string {
  return /mac|iphone|ipad/i.test(platform) ? '⌘↵' : 'Ctrl+Enter';
}

/** What to call the print chord on the operator's platform. Same input as
    `undoShortcutLabel`. */
export function printShortcutLabel(platform: string): string {
  return isMacPlatform(platform) ? '⌘P' : 'Ctrl+P';
}
