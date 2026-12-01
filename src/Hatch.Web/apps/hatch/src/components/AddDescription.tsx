/* What stands in the description's place on an issue that has only a
   Specification (HA-2929): one line saying no person has written one, and a
   button that opens the editor for its first writing. Never an empty box, and
   never a fold - there is nothing inside it to fold.

   Whether it is open is the one thing held here. Once the first save lands the
   caller sees a non-blank description and stops drawing this at all, so the
   two texts appear as they do everywhere else with no reload. */

import { useState, type ReactNode } from 'react';
import { Button } from '@hatch/ui';
import { ADD_DESCRIPTION_LABEL, NO_DESCRIPTION_LINE } from '../lib/issueTexts';
import { DescriptionEditor } from './DescriptionEditor';

export function AddDescription({
  value,
  onSave,
  error,
  projectId,
  editorClassName,
  previewClassName,
  rows,
  title,
}: {
  /** The stored description - blank here, but handed on so the editor's
      changed-underneath rule still reads the truth. */
  value: string;
  /** As DescriptionEditor's: writes the draft and answers whether it went through. */
  onSave: (next: string) => Promise<boolean>;
  error?: string | null;
  projectId?: number | null;
  editorClassName?: string;
  previewClassName?: string;
  rows?: number;
  /** The editor's heading, drawn once it is open. */
  title: ReactNode;
}) {
  const [adding, setAdding] = useState(false);

  if (!adding) {
    return (
      <div className="hatch-add-description">
        <p className="text-muted">{NO_DESCRIPTION_LINE}</p>
        <Button onClick={() => setAdding(true)}>{ADD_DESCRIPTION_LABEL}</Button>
      </div>
    );
  }

  return (
    <div className="hatch-add-description">
      <DescriptionEditor
        title={title}
        value={value}
        onSave={onSave}
        error={error}
        editorClassName={editorClassName}
        previewClassName={previewClassName}
        rows={rows}
        projectId={projectId}
        startEditing
      />
      <div className="hatch-form-actions">
        <Button onClick={() => setAdding(false)}>Cancel</Button>
      </div>
    </div>
  );
}
