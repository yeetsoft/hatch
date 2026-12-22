import { useState } from 'react';
import { Button, Field, Modal, SegmentedControl } from '@hatch/ui';
import { allTicked, canDownload, leaveOutOf, readinessPdfHref, tick, untick } from '../lib/readinessPdf';
import { sinceDay } from '../lib/readinessSince';
import { PDF_IDLE, pressReportPdf } from '../lib/reportPdf';
import type { PdfPress } from '../lib/reportPdf';
import type { Reader } from '../lib/reportSettings';
import type { ReadinessProject } from '../types';

const READERS: readonly { value: Reader; label: string }[] = [
  { value: 'client', label: 'Client' },
  { value: 'team', label: 'Team' },
];

/** The dialog's choices, drawn from props so a test can render it without a document: Project where the page holds
    more than one, Written for, Areas, the day the file's movement starts from, the server's sentence where it
    refused, then Download and Cancel. While the file is on its way (`press.preparing`) every control waits. */
export function ReadinessDownloadForm({
  projects,
  project,
  written,
  ticked,
  press,
  day,
  onProject,
  onWritten,
  onTick,
  onDownload,
  onCancel,
}: {
  projects: ReadinessProject[];
  project: ReadinessProject;
  written: Reader;
  ticked: ReadonlySet<number>;
  press: PdfPress;
  /** The page's own Since day, as the head says it: `7 Dec`. */
  day: string;
  onProject: (id: number) => void;
  onWritten: (reader: Reader) => void;
  onTick: (id: number, on: boolean) => void;
  onDownload: () => void;
  onCancel: () => void;
}) {
  const busy = press.preparing;

  return (
    <div className="hatch-area-dialog">
      {projects.length > 1 && (
        <Field label="Project">
          <select
            value={project.id}
            disabled={busy}
            onChange={(e) => onProject(Number(e.target.value))}
            aria-label="Project to download"
          >
            {projects.map((p) => (
              <option key={p.id} value={p.id}>
                {p.key} · {p.name}
              </option>
            ))}
          </select>
        </Field>
      )}
      <Field label="Written for" as="div">
        <SegmentedControl
          label="Written for"
          options={READERS}
          value={written}
          onSelect={(reader) => {
            if (!busy) onWritten(reader);
          }}
        />
      </Field>
      <fieldset className="hatch-readiness-download__areas" disabled={busy}>
        <legend>Areas</legend>
        {project.areas.length === 0 ? (
          <p className="text-muted">This project has no area yet.</p>
        ) : (
          project.areas.map((area) => (
            <label
              key={area.id}
              className={
                area.parentId === null
                  ? 'hatch-readiness-download__area'
                  : 'hatch-readiness-download__area hatch-readiness-download__area--under'
              }
            >
              <input type="checkbox" checked={ticked.has(area.id)} onChange={(e) => onTick(area.id, e.target.checked)} />
              {area.name}
            </label>
          ))
        )}
      </fieldset>
      <p className="text-muted">What moved: since {day}</p>
      {press.refusal && (
        <p className="text-danger" role="alert">
          {press.refusal}
        </p>
      )}
      <div className="hatch-form-actions">
        <Button disabled={busy} onClick={onCancel}>
          Cancel
        </Button>
        <Button variant="primary" disabled={busy || !canDownload(ticked)} onClick={onDownload}>
          {busy ? 'Preparing.' : 'Download'}
        </Button>
      </div>
    </div>
  );
}

/** The dialog's state: new on each opening, since the form is only drawn while it is open. Nothing is stored. */
function ReadinessDownloadDialog({
  projects,
  since,
  now,
  offsetMinutes,
  onClose,
}: {
  projects: ReadinessProject[];
  since: string;
  now: Date;
  offsetMinutes: number;
  onClose: () => void;
}) {
  const [chosen, setChosen] = useState(projects[0].id);
  const [written, setWritten] = useState<Reader>('client');
  const [ticked, setTicked] = useState<ReadonlySet<number>>(() => allTicked(projects[0]));
  const [press, setPress] = useState<PdfPress>(PDF_IDLE);

  const project = projects.find((p) => p.id === chosen) ?? projects[0];
  const closeUnlessBusy = () => {
    if (!press.preparing) onClose();
  };

  function download() {
    const href = readinessPdfHref({
      projectId: project.id,
      since,
      offsetMinutes,
      written,
      leaveOut: leaveOutOf(project, ticked),
    });
    void pressReportPdf(href, (next) => {
      setPress(next);
      // Only a success is idle after Preparing: a refusal keeps the dialog open with the choices as they were.
      if (!next.preparing && next.refusal === null) onClose();
    });
  }

  return (
    <Modal open onClose={closeUnlessBusy} title="Download PDF">
      <ReadinessDownloadForm
        projects={projects}
        project={project}
        written={written}
        ticked={ticked}
        press={press}
        day={sinceDay(since, now, offsetMinutes)}
        onProject={(id) => {
          const next = projects.find((p) => p.id === id) ?? projects[0];
          setChosen(next.id);
          setTicked(allTicked(next));
          setPress(PDF_IDLE);
        }}
        onWritten={setWritten}
        onTick={(id, on) => setTicked((t) => (on ? tick(project, t, id) : untick(project, t, id)))}
        onDownload={download}
        onCancel={closeUnlessBusy}
      />
    </Modal>
  );
}

/** The press in the page's heading that opens the Download PDF dialog. Shut, it is a closed Modal; open, a dialog that
    starts fresh each time, every area ticked and Client chosen. */
export function ReadinessDownloadButton({
  projects,
  since,
  now,
  offsetMinutes,
}: {
  projects: ReadinessProject[];
  /** The read's own instant: what the file's movement is counted from. */
  since: string;
  now: Date;
  /** The reader's clock, minutes east of UTC. */
  offsetMinutes: number;
}) {
  const [open, setOpen] = useState(false);

  return (
    <>
      <Button variant="secondary" className="hatch-readiness-download" onClick={() => setOpen(true)}>
        Download PDF
      </Button>
      {open && projects.length > 0 ? (
        <ReadinessDownloadDialog
          projects={projects}
          since={since}
          now={now}
          offsetMinutes={offsetMinutes}
          onClose={() => setOpen(false)}
        />
      ) : (
        <Modal open={false} onClose={() => setOpen(false)} title="" />
      )}
    </>
  );
}
