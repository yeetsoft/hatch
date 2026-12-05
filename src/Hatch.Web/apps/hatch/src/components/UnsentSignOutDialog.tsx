import { Button, Modal } from '@hatch/ui';

/** `1 change`, `2 changes`. */
function changesPhrase(count: number): string {
  return count === 1 ? '1 change' : `${count} changes`;
}

/**
 * The question in front of Sign out when Peck still holds changes Hatch has not
 * been sent. Signing out empties Peck's database from this phone, so those
 * changes would be lost; this says how many, and what the choices are.
 *
 * Losing is never the default: `Stay signed in` takes the focus, and Escape, the
 * scrim and the ✕ all mean Stay. Presentational, like ClearClaimDialog.
 */
export function UnsentSignOutDialog({
  unsent,
  onStay,
  onLose,
}: {
  /** How many changes have not been sent, or null when the dialog is shut. */
  unsent: number | null;
  onStay: () => void;
  onLose: () => void;
}) {
  if (unsent === null) return <Modal open={false} onClose={onStay} title="" />;

  return (
    <Modal open onClose={onStay} title="Sign out with changes unsent?">
      <div className="hatch-unsent-sign-out">
        <p>
          <strong>{changesPhrase(unsent)}</strong> made in Peck on this phone {unsent === 1 ? 'has' : 'have'} not been
          sent to Hatch. Signing out clears Peck from this phone, and {unsent === 1 ? 'it' : 'they'} would be lost.
        </p>

        <div className="hatch-form-actions">
          <Button autoFocus onClick={onStay}>
            Stay signed in
          </Button>
          <Button variant="danger" onClick={onLose}>
            Sign out and lose them
          </Button>
        </div>
      </div>
    </Modal>
  );
}
