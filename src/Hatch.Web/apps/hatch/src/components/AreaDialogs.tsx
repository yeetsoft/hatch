import { useState } from 'react';
import { Button, Field, Modal } from '@hatch/ui';
import {
  AREA_NAME_MAX,
  AREA_SUMMARY_MAX,
  areaDraftOk,
  underChoices,
  underLabel,
  writeAddArea,
  writeEditArea,
  writeMoveArea,
  writeRemoveArea,
} from '../lib/readinessShaping';
import type { ReadinessArea, ReadinessProject } from '../types';

/** What a dialog does once its write has gone through: read the page again. It may be async. */
type Changed = () => Promise<void> | void;

/** The value a select holds for a choice with no id - the top level. */
const TOP = '';

const parentOf = (value: string): number | null => (value === TOP ? null : Number(value));

/**
 * Adds an area, last among its siblings. The Project select comes first where the page holds more than one project,
 * and Under follows the project chosen. Shut, it is a closed Modal; open, a form that starts fresh each time, so what
 * a past press left typed never greets the next. A refusal shows in the dialog and leaves every field as typed.
 */
export function AddAreaDialog({
  open,
  projects,
  projectId,
  onClose,
  onChanged,
}: {
  open: boolean;
  projects: ReadinessProject[];
  /** The project to start on, where the press belongs to one; otherwise the first. */
  projectId?: number;
  onClose: () => void;
  onChanged: Changed;
}) {
  if (!open || projects.length === 0) return <Modal open={false} onClose={onClose} title="" />;

  return <AddAreaForm projects={projects} projectId={projectId} onClose={onClose} onChanged={onChanged} />;
}

function AddAreaForm({
  projects,
  projectId,
  onClose,
  onChanged,
}: {
  projects: ReadinessProject[];
  projectId?: number;
  onClose: () => void;
  onChanged: Changed;
}) {
  const [chosen, setChosen] = useState(projectId ?? projects[0].id);
  const [name, setName] = useState('');
  const [summary, setSummary] = useState('');
  const [under, setUnder] = useState(TOP);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const project = projects.find((p) => p.id === chosen) ?? projects[0];

  async function save() {
    setBusy(true);
    try {
      const refusal = await writeAddArea(project.id, name, summary, parentOf(under));
      if (refusal !== null) {
        setError(refusal);
        return;
      }
      onClose();
      await onChanged();
    } finally {
      setBusy(false);
    }
  }

  return (
    <Modal open onClose={onClose} title="Add an area">
      <div className="hatch-area-dialog">
        {projects.length > 1 && (
          <Field label="Project">
            <select
              value={project.id}
              disabled={busy}
              onChange={(e) => {
                setChosen(Number(e.target.value));
                setUnder(TOP);
              }}
              aria-label="Project to add the area to"
            >
              {projects.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.key} · {p.name}
                </option>
              ))}
            </select>
          </Field>
        )}
        <Field label={`Name (up to ${AREA_NAME_MAX} characters)`}>
          <input
            value={name}
            disabled={busy}
            maxLength={AREA_NAME_MAX}
            autoFocus
            onChange={(e) => setName(e.target.value)}
            aria-label="New area's name"
          />
        </Field>
        <Field label={`Summary (optional, up to ${AREA_SUMMARY_MAX} characters)`}>
          <input
            value={summary}
            disabled={busy}
            maxLength={AREA_SUMMARY_MAX}
            onChange={(e) => setSummary(e.target.value)}
            aria-label="New area's summary, optional"
          />
        </Field>
        <Field label="Under">
          <select value={under} disabled={busy} onChange={(e) => setUnder(e.target.value)} aria-label="Put the new area under">
            {underChoices(project).map((c) => (
              <option key={c.id ?? TOP} value={c.id ?? TOP}>
                {underLabel(c)}
              </option>
            ))}
          </select>
        </Field>
        <p className="text-muted">An area under another is read on its own. Its level never changes the level of the area above it.</p>
        {error && (
          <p className="text-danger" role="alert">
            {error}
          </p>
        )}
        <div className="hatch-form-actions">
          <Button disabled={busy} onClick={onClose}>
            Cancel
          </Button>
          <Button variant="primary" loading={busy} disabled={!areaDraftOk(name, summary)} onClick={() => void save()}>
            Add the area
          </Button>
        </div>
      </div>
    </Modal>
  );
}

/** Renames an area and rewrites its summary; a blank summary clears it. `area` is null while it is shut. */
export function RenameAreaDialog({
  area,
  onClose,
  onChanged,
}: {
  area: ReadinessArea | null;
  onClose: () => void;
  onChanged: Changed;
}) {
  if (!area) return <Modal open={false} onClose={onClose} title="" />;

  return <RenameAreaForm key={area.id} area={area} onClose={onClose} onChanged={onChanged} />;
}

function RenameAreaForm({ area, onClose, onChanged }: { area: ReadinessArea; onClose: () => void; onChanged: Changed }) {
  const [name, setName] = useState(area.name);
  const [summary, setSummary] = useState(area.summary ?? '');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function save() {
    setBusy(true);
    try {
      const refusal = await writeEditArea(area.id, name, summary);
      if (refusal !== null) {
        setError(refusal);
        return;
      }
      onClose();
      await onChanged();
    } finally {
      setBusy(false);
    }
  }

  return (
    <Modal open onClose={onClose} title={`Rename ${area.name}`}>
      <div className="hatch-area-dialog">
        <Field label={`Name (up to ${AREA_NAME_MAX} characters)`}>
          <input
            value={name}
            disabled={busy}
            maxLength={AREA_NAME_MAX}
            autoFocus
            onChange={(e) => setName(e.target.value)}
            aria-label={`Name: ${area.name}`}
          />
        </Field>
        <Field label={`Summary (optional, up to ${AREA_SUMMARY_MAX} characters)`}>
          <input
            value={summary}
            disabled={busy}
            maxLength={AREA_SUMMARY_MAX}
            onChange={(e) => setSummary(e.target.value)}
            aria-label={`Summary: ${area.name}`}
          />
        </Field>
        {error && (
          <p className="text-danger" role="alert">
            {error}
          </p>
        )}
        <div className="hatch-form-actions">
          <Button disabled={busy} onClick={onClose}>
            Cancel
          </Button>
          <Button variant="primary" loading={busy} disabled={!areaDraftOk(name, summary)} onClick={() => void save()}>
            Save
          </Button>
        </div>
      </div>
    </Modal>
  );
}

/**
 * Moves an area under another, or to the top level. It lists the project's top-level areas but the area itself and the
 * place it already sits, and says what stays the same wherever it goes. `area` is null while it is shut.
 */
export function MoveUnderDialog({
  area,
  project,
  onClose,
  onChanged,
}: {
  area: ReadinessArea | null;
  project: ReadinessProject;
  onClose: () => void;
  onChanged: Changed;
}) {
  if (!area) return <Modal open={false} onClose={onClose} title="" />;

  return <MoveUnderForm key={area.id} area={area} project={project} onClose={onClose} onChanged={onChanged} />;
}

function MoveUnderForm({
  area,
  project,
  onClose,
  onChanged,
}: {
  area: ReadinessArea;
  project: ReadinessProject;
  onClose: () => void;
  onChanged: Changed;
}) {
  const choices = underChoices(project, area.id).filter((c) => c.id !== area.parentId);
  const [under, setUnder] = useState(choices[0]?.id === null || choices[0] === undefined ? TOP : String(choices[0].id));
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function save() {
    setBusy(true);
    try {
      const refusal = await writeMoveArea(area.id, parentOf(under));
      if (refusal !== null) {
        setError(refusal);
        return;
      }
      onClose();
      await onChanged();
    } finally {
      setBusy(false);
    }
  }

  return (
    <Modal open onClose={onClose} title={`Move ${area.name}`}>
      <div className="hatch-area-dialog">
        <Field label="Under">
          <select
            value={under}
            disabled={busy}
            autoFocus
            onChange={(e) => setUnder(e.target.value)}
            aria-label={`Move ${area.name} under`}
          >
            {choices.map((c) => (
              <option key={c.id ?? TOP} value={c.id ?? TOP}>
                {underLabel(c)}
              </option>
            ))}
          </select>
        </Field>
        <p className="text-muted">
          {area.name} keeps its capabilities, its level and its goal wherever it sits. It goes last among the areas under
          the one you choose.
        </p>
        {error && (
          <p className="text-danger" role="alert">
            {error}
          </p>
        )}
        <div className="hatch-form-actions">
          <Button disabled={busy} onClick={onClose}>
            Cancel
          </Button>
          <Button variant="primary" loading={busy} onClick={() => void save()}>
            Move it
          </Button>
        </div>
      </div>
    </Modal>
  );
}

/** The speed bump in front of removing an area. `area` is null while it is shut. */
export function RemoveAreaDialog({
  area,
  onClose,
  onChanged,
}: {
  area: ReadinessArea | null;
  onClose: () => void;
  onChanged: Changed;
}) {
  if (!area) return <Modal open={false} onClose={onClose} title="" />;

  return <RemoveAreaForm key={area.id} area={area} onClose={onClose} onChanged={onChanged} />;
}

function RemoveAreaForm({ area, onClose, onChanged }: { area: ReadinessArea; onClose: () => void; onChanged: Changed }) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function remove() {
    setBusy(true);
    try {
      const refusal = await writeRemoveArea(area.id);
      if (refusal !== null) {
        setError(refusal);
        return;
      }
      onClose();
      await onChanged();
    } finally {
      setBusy(false);
    }
  }

  return (
    <Modal open onClose={onClose} title={`Remove ${area.name}?`}>
      <div className="hatch-area-dialog">
        <p>No capability is written on {area.name} and no area sits under it.</p>
        {error && (
          <p className="text-danger" role="alert">
            {error}
          </p>
        )}
        <div className="hatch-form-actions">
          <Button disabled={busy} onClick={onClose}>
            Leave it
          </Button>
          <Button variant="danger" loading={busy} onClick={() => void remove()}>
            Remove it
          </Button>
        </div>
      </div>
    </Modal>
  );
}

/** The press that opens the Add an area dialog - in the page header, and in a project's empty sentence. */
export function AddAreaButton({
  projects,
  projectId,
  onChanged,
  label = 'Add an area',
}: {
  projects: ReadinessProject[];
  projectId?: number;
  onChanged: Changed;
  label?: string;
}) {
  const [open, setOpen] = useState(false);

  return (
    <>
      <Button variant="primary" className="hatch-readiness-add" onClick={() => setOpen(true)}>
        {label}
      </Button>
      <AddAreaDialog
        open={open}
        projects={projects}
        projectId={projectId}
        onClose={() => setOpen(false)}
        onChanged={onChanged}
      />
    </>
  );
}
