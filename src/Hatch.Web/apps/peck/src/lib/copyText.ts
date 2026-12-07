/**
 * Puts text on the clipboard. False where the browser has no clipboard or refuses it, so the page can show the text
 * for the person to copy by hand. Nothing else is tried: the box is the fallback.
 */
export async function copyText(text: string): Promise<boolean> {
  try {
    if (!navigator.clipboard?.writeText) return false;
    await navigator.clipboard.writeText(text);
    return true;
  } catch {
    return false;
  }
}
