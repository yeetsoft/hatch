import { useState } from 'react';
import { createPortal } from 'react-dom';
import { Button } from '@hatch/ui';
import { AreaNoteForm } from './AreaNoteForm';
import { MoveUnderDialog, RemoveAreaDialog, RenameAreaDialog } from './AreaDialogs';
import { orderAfterMove, thisAreaLine, writeOrderAreas } from '../lib/readinessShaping';
import type { ReadinessArea, ReadinessProject } from '../types';

/**
 * The one quiet line at the foot of an open area: Rename, Move up, Move down, Move under, Note and Remove, each named for
 * its area. A press the area may not take is not drawn - the first sibling has no Move up, the last no Move down, an
 * area with areas under it neither Move under nor Remove, and one holding capabilities no Remove - and a sentence
 * under the line says why. A refusal from Move up or Move down shows under the line; the dialogs show their own.
 */
export function AreaFoot({
  area,
  project,
  onChanged,
}: {
  area: ReadinessArea;
  project: ReadinessProject;
  /** Reads the page again once a write has gone through. */
  onChanged: () => Promise<void> | void;
}) {
  const [dialog, setDialog] = useState<'rename' | 'move' | 'remove' | null>(null);
  const [noting, setNoting] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const line = thisAreaLine(area, project);

  async function step(direction: 'up' | 'down') {
    const request = orderAfterMove(project, area, direction);
    if (request === null) return;

    setBusy(true);
    setError(null);
    try {
      const refusal = await writeOrderAreas(project.id, request);
      if (refusal !== null) {
        setError(refusal);
        return;
      }
      await onChanged();
    } finally {
      setBusy(false);
    }
  }

  const close = () => setDialog(null);
  const press = 'hatch-readiness-areafoot__press';

  // A heading keeps any note it had, and neither draws nor offers one.
  const mayNote = area.level !== null;

  if (noting && mayNote) {
    return (
      <div className="hatch-readiness-areafoot">
        <AreaNoteForm area={area} onChanged={onChanged} onClose={() => setNoting(false)} />
      </div>
    );
  }

  return (
    <div className="hatch-readiness-areafoot">
      <div className="hatch-readiness-areafoot__row" role="group" aria-label={`This area: ${area.name}`}>
        <span className="hatch-readiness-areafoot__cap">This area</span>
        <Button className={press} aria-label={`Rename: ${area.name}`} onClick={() => setDialog('rename')}>
          Rename
        </Button>
        {line.moveUp && (
          <Button className={press} aria-label={`Move up: ${area.name}`} disabled={busy} onClick={() => void step('up')}>
            Move up
          </Button>
        )}
        {line.moveDown && (
          <Button className={press} aria-label={`Move down: ${area.name}`} disabled={busy} onClick={() => void step('down')}>
            Move down
          </Button>
        )}
        {line.moveUnder && (
          <Button className={press} aria-label={`Move under: ${area.name}`} onClick={() => setDialog('move')}>
            Move under
          </Button>
        )}
        {mayNote && (
          <Button className={press} aria-label={`Note: ${area.name}`} onClick={() => setNoting(true)}>
            Note
          </Button>
        )}
        {line.remove && (
          <Button className={press} aria-label={`Remove: ${area.name}`} onClick={() => setDialog('remove')}>
            Remove
          </Button>
        )}
      </div>
      {line.sentences.map((sentence) => (
        <p key={sentence} className="hatch-readiness-areafoot__why">
          {sentence}
        </p>
      ))}
      {error && (
        <p className="text-danger" role="alert">
          {error}
        </p>
      )}
      {/* Drawn on the body, not here: the open detail's opening animation leaves it a stacking context of its own, so a
          dialog inside it is painted over by the next open area's detail. Only while one is open, so nothing is
          portalled in a static render, which has no document to put it in. */}
      {dialog !== null &&
        createPortal(
          <>
            <RenameAreaDialog area={dialog === 'rename' ? area : null} onClose={close} onChanged={onChanged} />
            <MoveUnderDialog area={dialog === 'move' ? area : null} project={project} onClose={close} onChanged={onChanged} />
            <RemoveAreaDialog area={dialog === 'remove' ? area : null} onClose={close} onChanged={onChanged} />
          </>,
          document.body,
        )}
    </div>
  );
}
