/* A description, read and written in one place.

   Two screens edit one now - the issue page and the board's peek - and one
   copy of the behaviour in each is two markdown renderers, two rules for when
   Save is offered and two ways a refusal is reported, which drift. So the
   toggle, the draft, the dirty rule and the empty state live here, and a
   caller is left with the request it owns and the chrome it draws.

   What is deliberately not here: whether the description has arrived. The
   editor is mounted only once there is a string to edit, so `value` is never
   nullable - which is what lets the issue page, where the description comes
   down with the page, use it with no loading branch at all. */

import { useRef, useState, type ReactNode } from 'react';
import { Button } from '@hatch/ui';
import { editDraft, isDirty, openDraft, receiveKnown, revert } from '../lib/draft';
import { useHoldsUnsavedText } from '../lib/unsavedText';
import { removeAttachmentLinks } from '../lib/attachmentList';
import { appendBlock } from '../lib/descriptionImage';
import { renderMarkdown } from '../lib/markdown';
import { useKeyboardInset, usePhone } from '../lib/viewport';
import { AttachmentDropZone } from './AttachmentDropZone';
import { AttachmentList } from './AttachmentList';
import { MarkdownEditor, type MarkdownEditorHandle } from './MarkdownEditor';
import { ProseClamp } from './ProseClamp';

export function DescriptionEditor({
  title,
  note,
  value,
  onSave,
  error,
  editorClassName,
  previewClassName,
  clampTo,
  rows = 16,
  noun = 'description',
  projectId,
  startEditing = false,
}: {
  /** The section's heading, drawn beside the controls. A node rather than a
      string because the level differs: <h2> on the page, <h4> inside a dialog
      whose own title is an <h3>. */
  title: ReactNode;
  /** A line drawn under the heading and above the editor, where the caller has
      something to say of the text itself - the peek's left-whole line. */
  note?: ReactNode;
  /** The description as it is stored. */
  value: string;
  /** Writes the draft, and answers whether it went through. The caller owns
      the request and the error; this never sees a rejection, so `onSave` must
      catch and return false rather than throw. */
  onSave: (next: string) => Promise<boolean>;
  /** What the last save was refused with, in the server's words. Drawn inside
      the section. Left off by a caller that reports errors somewhere else. */
  error?: string | null;
  /** Appended to the editor's classes: the ceiling differs by call site. */
  editorClassName?: string;
  /** Appended to the rendered markdown's, for a call site that has to cap the
      preview too. The issue page does not - the page scrolls, and a brief that
      runs long should run long there. A dialog does, because a dialog cannot
      be scrolled past its own actions. */
  previewClassName?: string;
  /** How many top-level blocks the preview shows before fading and offering
      More (HA-332) - the issue page's call alone; left off, the preview is
      the whole text, as it is on the board peek. Never set alongside
      `previewClassName`: the two call sites need one or the other, not both. */
  clampTo?: number | null;
  /** The height the box opens at, which differs for the same reason. */
  rows?: number;
  /** What this editor writes about, in lower case; drives the empty state,
      the changed-underneath sentence and the box's aria-label. */
  noun?: string;
  /** The project a drop or a paste's upload is sent against, so the
      attachment it creates can be linked. */
  projectId?: number | null;
  /** Opens in the editor rather than the preview - for a caller that was just
      asked to write the text. Left off, every caller opens as it always has. */
  startEditing?: boolean;
}) {
  const [draft, setDraft] = useState(() => openDraft(value));
  const [preview, setPreview] = useState(!startEditing);
  const [saving, setSaving] = useState(false);
  const [attachmentError, setAttachmentError] = useState<string | null>(null);
  const phone = usePhone();
  const inset = useKeyboardInset();
  const editorRef = useRef<MarkdownEditorHandle>(null);

  // The functional update: an upload outlives the render that started it, so
  // what it appends to has to be read fresh when it lands, not captured here.
  function append(text: string) {
    setDraft((d) => editDraft(d, appendBlock(d.text, text)));
    setPreview(false);
  }

  // Same reasoning as the title's - see InlineTitle on the issue page. A save
  // landing underneath the editor is the new stored text - but a draft in
  // progress is never replaced (HA-156): receiveKnown keeps a dirty draft's
  // text and flags it `changed` instead of silently overwriting it.
  if (value !== draft.known) setDraft((d) => receiveKnown(d, value));

  // Its own state rather than a `busy` prop: this is exactly the span of the
  // promise it is already awaiting, and two booleans for one await is two
  // things that can come to disagree.
  async function submit() {
    if (saving) return;
    setSaving(true);
    const ok = await onSave(draft.text);
    setSaving(false);
    // A refusal leaves the draft, the view and the scroll exactly as they
    // were: nothing typed is lost to a failed request.
    if (ok) setPreview(true);
  }

  function handleAttachmentDeleted(id: string) {
    const next = removeAttachmentLinks(draft.text, id);
    const wasClean = !isDirty(draft);
    setAttachmentError(null);
    setDraft((d) => editDraft(d, next));
    if (wasClean) void onSave(next);
  }

  // Discards the draft and goes back to the stored text - Cancel and "take
  // the new version" (below) are the same action.
  function cancel() {
    setDraft(revert(draft));
    setPreview(true);
  }

  const dirty = isDirty(draft);
  useHoldsUnsavedText(dirty);

  return (
    <AttachmentDropZone editor={editorRef} onAppend={append} projectId={projectId}>
      <div className="hatch-section-head">
        {title}
        <div className="hatch-section-actions">
          <Button onClick={() => setPreview(!preview)}>{preview ? 'Edit' : 'Preview'}</Button>
          {/* Offered on the draft differing alone, in both views - which is
              what makes Edit, Preview, Save work. At phone width Save moves to
              the bar pinned above the keyboard (below), so the box that just
              grew cannot push it off screen. */}
          {dirty && !phone && (
            <Button variant="primary" loading={saving} onClick={() => void submit()}>
              Save
            </Button>
          )}
        </div>
      </div>

      {note}
      {error && <p className="text-danger">{error}</p>}
      {attachmentError && <p className="text-danger">{attachmentError}</p>}

      {draft.changed && (
        <p className="text-muted">
          The {noun} changed while this was being edited.{' '}
          <Button onClick={() => setDraft(revert(draft))}>Take the new version</Button>
        </p>
      )}

      {preview ? (
        // The draft, not the stored text: Preview shows what Save would write.
        draft.text.trim() ? (
          clampTo !== undefined ? (
            <ProseClamp source={draft.text} limit={clampTo} />
          ) : (
            // Sanitized by renderMarkdown - nothing from the database is trusted markup.
            <div
              className={`hatch-markdown${previewClassName ? ` ${previewClassName}` : ''}`}
              dangerouslySetInnerHTML={{ __html: renderMarkdown(draft.text) }}
            />
          )
        ) : (
          <p className="text-muted">No {noun} yet.</p>
        )
      ) : (
        // `rows` is the height it opens at and the floor it never goes back
        // under; the editor measures its own growth.
        <MarkdownEditor
          value={draft.text}
          onChange={(text) => setDraft(editDraft(draft, text))}
          rows={rows}
          className={editorClassName}
          ariaLabel={noun.charAt(0).toUpperCase() + noun.slice(1)}
          handle={editorRef}
          attachmentProjectId={projectId}
        />
      )}

      {/* Outside both branches so it shows in Edit and Preview and is never
          remounted by the toggle; reads the draft, not the stored text, so a
          file dropped a moment ago is listed before Save. */}
      <AttachmentList text={draft.text} onDeleted={handleAttachmentDeleted} onDeleteError={setAttachmentError} />

      {/* Save and Cancel, pinned above the keyboard at phone width so they
          are never out of reach while the description is dirty - AC3. Above
          the breakpoint the section head keeps them, unchanged. */}
      {dirty && phone && (
        <div className="hatch-description-bar" style={{ bottom: `${inset}px` }}>
          <div className="hatch-form-actions">
            <Button onClick={cancel}>Cancel</Button>
            <Button variant="primary" loading={saving} onClick={() => void submit()}>
              Save
            </Button>
          </div>
        </div>
      )}
    </AttachmentDropZone>
  );
}
