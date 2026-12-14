/* Attaching a file to a note: an **Attach** button, and a drop surface round the box.

   Paste is not here - the shared editor catches it in both of its bodies, and NoteBox hands it
   `uploadAttachmentFile`. All three ways share that one function, so a picture is shrunk, a
   refusal is the route's own sentence and the link is the same markdown whichever way it came.

   DROP LISTENERS ARE NATIVE, on the wrapper, capture phase - the reach the editor's own paste
   listener uses to get there before Monaco does. A drag that carries no files (text, a link) is
   left alone: every handler returns at once unless `dragHasFiles` says otherwise.

   The props that outlive a render - `box`, `onUploading` - are read through refs refreshed each
   render, since an upload outlives the render that started it. */
import { useEffect, useRef, useState, type ChangeEvent, type ReactNode, type RefObject } from 'react';
import type { MarkdownEditorHandle } from '@hatch/ui/markdownEditor';
import { dragHasFiles } from '../lib/attachmentImage';
import { outcomeSentence } from '../lib/clockWords';
import { uploadAttachmentFile } from '../lib/shrinkImage';
import { useSignal } from '../lib/useSignal';
import { TrackUpload } from './trackUpload';

const TRY_AGAIN = 'Hatch could not do that. Try again.';

const sentenceOf = (error: unknown): string => (error instanceof Error && error.message !== '' ? error.message : TRY_AGAIN);

/** Uploads `files` one after another, in order, and joins their markdown with a newline. Stops at the first refusal -
    later files are never sent - and names the file in the sentence when more than one was dropped. */
async function markdownForFiles(files: readonly File[]): Promise<string> {
  const blocks: string[] = [];
  for (const file of files) {
    try {
      blocks.push(await uploadAttachmentFile(file));
    } catch (error) {
      throw new Error(files.length === 1 ? sentenceOf(error) : `${file.name}: ${sentenceOf(error)}`);
    }
  }
  return blocks.join('\n');
}

/**
 * The box (`children`), a drop surface round it, and under it a row holding **Attach** and whatever else the screen
 * puts beside it (`actions`, where **Ticket** goes). The link is written into the note's text at the caret as
 * markdown; a file Hatch refuses leaves the text as it was and shows Hatch's own sentence. `onUploading` is true for
 * the span of an upload, win or lose, so **Save** can wait for it. With no signal **Attach** is disabled and says so.
 */
export function AttachControl({
  box,
  disabled = false,
  onUploading,
  actions,
  children,
}: {
  /** The note box the link is written into. */
  box: RefObject<MarkdownEditorHandle | null>;
  /** The screen is busy, so no file is taken. */
  disabled?: boolean;
  onUploading: (busy: boolean) => void;
  actions?: ReactNode;
  children: ReactNode;
}) {
  const signal = useSignal();
  const zone = useRef<HTMLDivElement>(null);
  const picker = useRef<HTMLInputElement>(null);
  const depth = useRef(0);
  const working = useRef(false);
  // Uploads on their way, whichever way they were started: the screen is told when the first begins and the last ends.
  const inFlight = useRef(0);
  const live = useRef(true);
  const [dragging, setDragging] = useState(false);
  const [busy, setBusy] = useState(false);
  const [sentence, setSentence] = useState<string | null>(null);

  const boxRef = useRef(box);
  const uploadingRef = useRef(onUploading);
  useEffect(() => {
    boxRef.current = box;
    uploadingRef.current = onUploading;
  });

  useEffect(() => {
    live.current = true;
    return () => {
      live.current = false;
    };
  }, []);

  function begin() {
    inFlight.current += 1;
    uploadingRef.current(true);
  }

  function end() {
    inFlight.current -= 1;
    if (inFlight.current <= 0) {
      inFlight.current = 0;
      uploadingRef.current(false);
    }
  }

  /** Counts `work` as an upload on its way, win or lose. */
  function track<T>(work: Promise<T>): Promise<T> {
    begin();
    return work.finally(end);
  }
  const trackRef = useRef(track);
  useEffect(() => {
    trackRef.current = track;
  });
  // Stable, so the editor's paste handler is not handed a new function on every render.
  const [tracker] = useState(() => <T,>(work: Promise<T>) => trackRef.current(work));

  async function attach(files: readonly File[]) {
    if (files.length === 0 || working.current) return;
    working.current = true;
    setBusy(true);
    setSentence(null);
    begin();

    // Taken now: by the time the file is stored the focus has moved, to the button or nowhere.
    const selection = boxRef.current.current?.getSelection() ?? null;
    let markdown: string | null = null;
    let refused: string | null = null;
    try {
      markdown = await markdownForFiles(files);
    } catch (error) {
      refused = sentenceOf(error);
    }

    if (markdown !== null && live.current) {
      const handle = boxRef.current.current;
      if (handle !== null) {
        if (selection !== null) handle.setSelection(selection.start, selection.end);
        else handle.focus();
      }
      if (handle === null || !handle.insertAtCaret(markdown)) refused = 'Hatch stored the file, but its link could not be placed. Try again.';
    }

    working.current = false;
    end();
    if (!live.current) return;
    setBusy(false);
    setSentence(refused);
  }

  const attachRef = useRef(attach);
  useEffect(() => {
    attachRef.current = attach;
  });

  useEffect(() => {
    const el = zone.current;
    if (!el || disabled) return;

    const carriesFiles = (e: DragEvent) => dragHasFiles(Array.from(e.dataTransfer?.types ?? []));

    const onDragEnter = (e: DragEvent) => {
      if (!carriesFiles(e)) return;
      depth.current += 1;
      setDragging(true);
    };
    const onDragLeave = (e: DragEvent) => {
      if (!carriesFiles(e)) return;
      depth.current -= 1;
      if (depth.current <= 0) {
        depth.current = 0;
        setDragging(false);
      }
    };
    const onDragOver = (e: DragEvent) => {
      if (!carriesFiles(e)) return;
      e.preventDefault();
      e.stopPropagation();
      if (e.dataTransfer) e.dataTransfer.dropEffect = 'copy';
    };
    const onDrop = (e: DragEvent) => {
      if (!carriesFiles(e)) return;
      e.preventDefault();
      e.stopPropagation();
      depth.current = 0;
      setDragging(false);
      void attachRef.current(Array.from(e.dataTransfer?.files ?? []));
    };

    el.addEventListener('dragenter', onDragEnter, true);
    el.addEventListener('dragleave', onDragLeave, true);
    el.addEventListener('dragover', onDragOver, true);
    el.addEventListener('drop', onDrop, true);
    return () => {
      el.removeEventListener('dragenter', onDragEnter, true);
      el.removeEventListener('dragleave', onDragLeave, true);
      el.removeEventListener('dragover', onDragOver, true);
      el.removeEventListener('drop', onDrop, true);
    };
  }, [disabled]);

  function picked(event: ChangeEvent<HTMLInputElement>) {
    const files = Array.from(event.target.files ?? []);
    // Cleared, so the same file picked again is a change.
    event.target.value = '';
    void attach(files);
  }

  return (
    <TrackUpload.Provider value={tracker}>
      <div ref={zone} className="peck-dropzone">
        {children}
        {dragging && (
          <div className="peck-dropzone__overlay" aria-hidden="true">
            Drop to attach
          </div>
        )}
      </div>
      <div className="peck-ticket-row">
        {/* No `accept` and no `multiple`: a phone's chooser then offers the camera, the photos and the files. */}
        <input ref={picker} type="file" className="peck-sr-only" tabIndex={-1} aria-hidden="true" onChange={picked} />
        <button
          type="button"
          className="peck-button peck-button--quiet peck-attach-button"
          disabled={disabled || busy || !signal}
          onClick={() => picker.current?.click()}
        >
          Attach
        </button>
        {actions}
        {!signal && (
          <span className="peck-muted peck-attach-said" role="status">
            {outcomeSentence('attach', { kind: 'needs-signal' })}
          </span>
        )}
        {busy && (
          <span className="peck-muted peck-attach-said" role="status">
            Uploading a file…
          </span>
        )}
      </div>
      {sentence !== null && (
        <p role="alert" className="peck-note-sentence">
          {sentence}
        </p>
      )}
    </TrackUpload.Provider>
  );
}
