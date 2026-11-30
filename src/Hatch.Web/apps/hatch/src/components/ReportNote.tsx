import { Button } from '@hatch/ui';
import { noteFoot, type ReportNoteEntry } from '../lib/reportNote';
import type { Reader } from '../lib/reportSettings';
import type { Project } from '../types';

/**
 * The team's note under the report's summary, drawn from props.
 *
 * One block for each project that has a note in the period, in the order of the
 * projects. The note is a React child of a `<p>`, so it is text and nothing
 * else: no markdown, no HTML, and its line breaks kept by the stylesheet. Where
 * the report covers more than one project each block says whose it is. Client
 * view draws the note and not who typed it; Team view adds the foot.
 *
 * **Edit note** is Team's, and only where `canEdit`: on each block, and alone
 * on its own line where a first note could be written - where the report has
 * one project and it has no note, or where it has several. The line is drawn
 * only where some project is in `writable`, so no button takes words the report
 * cannot draw. Pressing it says which project, or `null` where the dialog should
 * ask.
 */
export function ReportNotes({
  notes,
  projects,
  writable,
  reader,
  now,
  canEdit,
  onEdit,
}: {
  notes: ReportNoteEntry[];
  /** The projects the report covers. */
  projects: Project[];
  /** Those of them a saved note would be drawn for: the ones with a row. */
  writable: Project[];
  reader: Reader;
  now: Date;
  canEdit: boolean;
  onEdit: (projectId: number | null) => void;
}) {
  const several = projects.length > 1;
  const editable = canEdit && reader === 'team';
  /* One project with no note has nothing on the page to hold the button; several
     projects have a note for only some, and a first one is written from here. */
  const alone = editable && writable.length > 0 && (several || notes.length === 0);

  if (notes.length === 0 && !alone) return null;

  return (
    <>
      {notes.map(({ project, note }) => (
        <section key={project.id} className="hatch-ambition-report-note" aria-label={`A note from the team, ${project.name}`}>
          <h3 className="hatch-ambition-report-note__heading">
            A note from the team
            {several && <span className="hatch-ambition-report-note__project"> · {project.name}</span>}
          </h3>
          <p className="hatch-ambition-report-note__text">{note.note}</p>
          {reader === 'team' && <p className="hatch-ambition-report-note__foot">{noteFoot(note, now)}</p>}
          {editable && (
            <div className="hatch-ambition-report-note__actions">
              <Button aria-label={several ? `Edit note for ${project.name}` : undefined} onClick={() => onEdit(project.id)}>
                Edit note
              </Button>
            </div>
          )}
        </section>
      ))}
      {alone && (
        <div className="hatch-ambition-report-note__alone">
          <Button onClick={() => onEdit(several ? null : writable[0].id)}>Edit note</Button>
        </div>
      )}
    </>
  );
}
