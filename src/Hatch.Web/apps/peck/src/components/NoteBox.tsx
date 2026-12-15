/* The box a note is written in: the shared editor (@hatch/ui/markdownEditor),
   dressed in Peck's own colours and typefaces and coloured for the device's
   light or dark setting (useResolvedTheme) - Peck wears no look of its own,
   so there is no palette to re-colour for. Every note box in Peck goes
   through this one wrapper, as apps/hatch's own thin MarkdownEditor.tsx does
   for the board.

   A picture pasted into either body is attached through `uploadAttachmentFile`
   (the Attach button and a drop are AttachControl's), and counted by it as an
   upload on its way. Nothing here is
   `deferred`: each of Peck's three boxes is opened by a gesture - the note
   form, Edit, Add a note - or is the page's own purpose, so none should wait
   for a focus that may never come. */
import { useContext, type Ref } from 'react';
import { MarkdownEditor, type MarkdownEditorHandle } from '@hatch/ui/markdownEditor';
import { isImageType } from '../lib/attachmentImage';
import { uploadAttachmentFile } from '../lib/shrinkImage';
import { useResolvedTheme } from '../lib/useResolvedTheme';
import { TrackUpload } from './trackUpload';
import type { TicketField } from './TicketButton';

export type { MarkdownEditorHandle };

/** A note box as `TicketButton` needs it: the handle already knows the selection and gives focus back, and no note
    has a character limit. */
export function noteBoxField(handle: MarkdownEditorHandle | null, value: string): TicketField | null {
  if (handle === null) return null;
  const selection = handle.getSelection();
  return {
    value,
    selectionStart: selection?.start ?? null,
    selectionEnd: selection?.end ?? null,
    maxLength: -1,
    focus: () => handle.focus(),
    setSelectionRange: (start, end) => handle.setSelection(start, end),
  };
}

export function NoteBox({
  id,
  value,
  onChange,
  rows,
  ariaLabel,
  readOnly,
  onCtrlEnter,
  handle,
}: {
  id: string;
  value: string;
  onChange: (text: string) => void;
  /** The height it opens at, and the floor it never goes back under. */
  rows: number;
  /** What a screen reader calls it: the label's own text. */
  ariaLabel: string;
  readOnly?: boolean;
  /** Meta/Ctrl+Enter pressed in the box. */
  onCtrlEnter?: () => void;
  handle?: Ref<MarkdownEditorHandle>;
}) {
  const resolved = useResolvedTheme();
  // Inside an AttachControl, a pasted picture counts as an upload on its way, so Save waits for it.
  const track = useContext(TrackUpload);
  return (
    <MarkdownEditor
      id={id}
      value={value}
      onChange={onChange}
      rows={rows}
      ariaLabel={ariaLabel}
      readOnly={readOnly}
      onCtrlEnter={onCtrlEnter}
      handle={handle}
      onPasteImage={(file) => (track === null ? uploadAttachmentFile(file) : track(uploadAttachmentFile(file)))}
      acceptsImage={(file) => isImageType(file.type)}
      className={`peck-note-box${readOnly ? ' peck-note-box--readonly' : ''}`}
      resolved={resolved}
    />
  );
}
