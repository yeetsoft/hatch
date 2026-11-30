import { useEffect, useState } from 'react';
import { Button, Field, Modal } from '@hatch/ui';
import { getProjectReportNote, putProjectReportNote } from '../api/client';
import { shapeProject } from '../lib/ambitionShape';
import { message } from '../lib/errors';
import { noteCount, NOTE_MAX, noteLength, staleNoteLine } from '../lib/reportNote';
import type { Project, ProjectReportNote } from '../types';
import { ProjectChooser } from './ProjectChooser';

/**
 * The dialog where a person writes, changes or clears a project's report note.
 *
 * Self-fetching, as FindingBugDialog is: the box opens holding the note the
 * project's own route stores, which may be older than the report's period.
 * `Modal` draws nothing while closed, so each opening starts from a fresh read.
 * A refusal leaves the dialog mounted, so the words stay and the server's own
 * sentence is shown. Save and Clear call `onSaved` so the report is read again.
 */
export function ReportNoteDialog({
  open,
  projects,
  projectId,
  from,
  now,
  onClose,
  onSaved,
}: {
  open: boolean;
  /** The projects a note can be written for, offered where `projectId` names none. */
  projects: Project[];
  /** The project the dialog is for, or null to pick one (or take the only one). */
  projectId: number | null;
  /** The first day of the report's period; null where it has none. */
  from: Date | null;
  now: Date;
  onClose: () => void;
  onSaved: () => void;
}) {
  return (
    <Modal open={open} onClose={onClose} title="Note from the team">
      <ReportNoteForm
        projects={projects}
        projectId={projectId}
        from={from}
        now={now}
        onClose={onClose}
        onSaved={onSaved}
      />
    </Modal>
  );
}

/** The picker, the box and the buttons, holding the words. Its own component so
    they go with the dialog's contents when it closes. */
export function ReportNoteForm({
  projects,
  projectId: fixed,
  from,
  now,
  onClose,
  onSaved,
}: {
  projects: Project[];
  projectId: number | null;
  from: Date | null;
  now: Date;
  onClose: () => void;
  onSaved: () => void;
}) {
  const [picked, setPicked] = useState<number | null>(null);
  const [stored, setStored] = useState<ProjectReportNote | null>(null);
  const [text, setText] = useState('');
  const [loading, setLoading] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const projectId = fixed ?? shapeProject(picked, projects);
  const choosing = fixed === null && projects.length !== 1;

  /* The project's own note, read whenever the project is one: on opening, and
     again when a different one is picked. */
  useEffect(() => {
    setStored(null);
    setText('');
    setError(null);
    if (projectId === null) return;

    let alive = true;
    setLoading(true);
    getProjectReportNote(projectId)
      .then((read) => {
        if (!alive) return;
        setStored(read);
        setText(read.note ?? '');
      })
      .catch((err: unknown) => {
        if (alive) setError(message(err));
      })
      .finally(() => {
        if (alive) setLoading(false);
      });

    return () => {
      alive = false;
    };
  }, [projectId]);

  async function write(note: string | null) {
    if (projectId === null) return;

    setSaving(true);
    setError(null);
    try {
      await putProjectReportNote(projectId, note);
      onSaved();
      onClose();
    } catch (err) {
      /* The dialog stays and so do the words. */
      setError(message(err));
    } finally {
      setSaving(false);
    }
  }

  const length = noteLength(text);
  const hasStored = stored?.note != null;
  const stale = staleNoteLine(stored, from, now);
  const busy = loading || saving;

  return (
    <div className="hatch-report-note-dialog">
      {choosing && (
        <ProjectChooser projects={projects} value={projectId} onChange={setPicked} legend="Project" />
      )}

      {stale && <p className="text-muted hatch-report-note-dialog__stale">{stale}</p>}

      <Field label="Note" hint={noteCount(text)} error={length > NOTE_MAX ? `A note is at most ${NOTE_MAX} characters.` : undefined}>
        <textarea
          rows={6}
          value={text}
          disabled={projectId === null || loading}
          onChange={(e) => setText(e.target.value)}
        />
      </Field>

      {error && <p className="text-danger">{error}</p>}

      <div className="hatch-form-actions">
        <Button onClick={onClose}>Cancel</Button>
        {hasStored && (
          <Button variant="danger" disabled={busy} onClick={() => void write(null)}>
            Clear note
          </Button>
        )}
        <Button
          variant="primary"
          loading={saving}
          disabled={busy || projectId === null || length === 0 || length > NOTE_MAX}
          onClick={() => void write(text.trim())}
        >
          Save
        </Button>
      </div>
    </div>
  );
}
