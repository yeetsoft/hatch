/**
 * What a dialog does once its write has gone through: wait for the page behind
 * it to read the new state, and only then close. A dialog that closes first
 * can be opened again before the list has reloaded, and then reads the old
 * values. A refusal from `onSaved` reaches the caller's catch, so the dialog
 * stays open and shows it.
 */
export async function savedThenClose(onSaved: () => void | Promise<void>, onClose: () => void): Promise<void> {
  await onSaved();
  onClose();
}
