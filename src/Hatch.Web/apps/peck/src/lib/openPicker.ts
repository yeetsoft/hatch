/** Opens the phone's own date picker on `input`; where `showPicker` is missing or refuses, the field is focused and clicked, which opens it on the phones that have no `showPicker`. */
export function openPicker(input: HTMLInputElement): void {
  try {
    if (typeof input.showPicker === 'function') {
      input.showPicker();
      return;
    }
  } catch {
    // A browser that will not show it from here (no gesture, not shown yet): the click below is the fallback.
  }
  input.focus();
  input.click();
}
