import { Button, Modal } from '@hatch/ui';
import { moveTitle } from '../lib/childBulk';
import type { MoveNotes } from '../lib/childBulk';
import type { IssueCard, Status } from '../types';

/**
 * The second look before several children move to one column. It names every
 * ticked child, says which are already in that column and stay as they are, and
 * which have open work beneath them - which does not move with them.
 *
 * Presentational, and rendered unconditionally for the reason
 * ContributionMoveDialog is. Dismissing by escape, the scrim or the ✕ means
 * Leave them, and Leave them sends nothing.
 */
export function BulkMoveDialog({
  cards,
  column,
  notes,
  busy,
  error,
  onConfirm,
  onClose,
}: {
  /** The ticked children to move, or null when nothing is being asked. */
  cards: IssueCard[] | null;
  column: Status | null;
  notes: MoveNotes;
  /** The request is out: the confirm stops taking presses and says so. */
  busy: boolean;
  /** What the request was refused with, as a sentence. Null while nothing has. */
  error: string | null;
  onConfirm: () => void;
  onClose: () => void;
}) {
  if (!cards || !column) return <Modal open={false} onClose={onClose} title="" />;

  return (
    <Modal open onClose={onClose} title={moveTitle(cards.length, column)}>
      <div className="hatch-wip-override">
        <ul className="hatch-bulk-move-list">
          {cards.map((card) => (
            <li key={card.key}>
              <code>{card.key}</code> {card.title}
              {notes.already.includes(card) && <span className="text-muted"> — already in {column.name}, stays</span>}
              {notes.withWork.includes(card) && (
                <span className="text-muted"> — has open work beneath, which does not move</span>
              )}
            </li>
          ))}
        </ul>

        {error && <p className="text-danger">{error}</p>}

        <div className="hatch-form-actions">
          <Button onClick={onClose}>Leave them</Button>
          <Button variant="primary" loading={busy} onClick={onConfirm}>
            Move them
          </Button>
        </div>
      </div>
    </Modal>
  );
}
