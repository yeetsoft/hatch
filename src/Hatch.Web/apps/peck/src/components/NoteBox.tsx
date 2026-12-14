/* The box a note is written in: the shared editor (@hatch/ui/markdownEditor),
   dressed in Peck's own colours and typefaces and coloured for the device's
   light or dark setting (useResolvedTheme) - Peck wears no look of its own,
   so there is no palette to re-colour for. Every note box in Peck goes
   through this one wrapper, as apps/hatch's own thin MarkdownEditor.tsx does
   for the board.

   Nothing here pastes a picture (HA-3252 adds that) and nothing here is
   `deferred`: each of Peck's three boxes is opened by a gesture - the note
   form, Edit, Add a note - or is the page's own purpose, so none should wait
   for a focus that may never come. */
import type { Ref } from 'react';
import { MarkdownEditor, type MarkdownEditorHandle } from '@hatch/ui/markdownEditor';
import { useResolvedTheme } from '../lib/useResolvedTheme';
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
      className={`peck-note-box${readOnly ? ' peck-note-box--readonly' : ''}`}
      resolved={resolved}
    />
  );
}
