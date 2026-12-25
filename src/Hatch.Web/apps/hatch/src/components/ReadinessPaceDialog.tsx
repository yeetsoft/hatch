import { useState } from 'react';
import { Button, Field, Modal } from '@hatch/ui';
import { getProjects, putProjectAgentAllowance, putProjectClimbs, putProjectShaping } from '../api/client';
import {
  ALLOWANCE_NEEDS_A_LADDER,
  ALLOWANCE_ON_THE_OWNER,
  CLIMBS_NEED_A_LADDER,
  UNTOUCHED,
  allowanceSentence,
  allowanceStanding,
  climbsSentence,
  climbsStanding,
  keptAfterSave,
  paceChanged,
  savePace,
  savedText,
  shapingSentence,
  shapingStanding,
  type PaceSaved,
  type PaceSetting,
  type PaceTyped,
} from '../lib/readinessPace';
import { useLoaded } from '../lib/useLoaded';
import type { Project, ReadinessProject } from '../types';

const LABELS: Record<PaceSetting, string> = {
  climbs: 'Areas climbing at once',
  allowance: 'Pitches an agent may start a day',
  shaping: 'Shaping tickets filed a day',
};

const LIMITS: Record<PaceSetting, { min: number; max: number }> = {
  climbs: { min: 1, max: 100 },
  allowance: { min: 0, max: 100 },
  shaping: { min: 1, max: 100 },
};

/** One setting: its box for an owner or its name for anyone else, then what it does and where the project stands. */
function Setting({
  setting,
  value,
  placeholder,
  canEdit,
  error,
  lines,
  onType,
}: {
  setting: PaceSetting;
  value: string;
  placeholder?: string;
  canEdit: boolean;
  error?: string;
  /** The sentences under the box; a null one is left out. */
  lines: (string | null)[];
  onType: (setting: PaceSetting, value: string) => void;
}) {
  return (
    <section className="hatch-readiness-pace__setting" data-pace={setting}>
      {canEdit ? (
        <Field label={LABELS[setting]} error={error}>
          <input
            type="number"
            inputMode="numeric"
            min={LIMITS[setting].min}
            max={LIMITS[setting].max}
            placeholder={placeholder}
            value={value}
            onChange={(e) => onType(setting, e.target.value)}
          />
        </Field>
      ) : (
        <h4 className="hatch-readiness-detail__heading">{LABELS[setting]}</h4>
      )}
      {lines.map((line) => line !== null && <p key={line}>{line}</p>)}
    </section>
  );
}

/** The dialog's body drawn from props, so a test can render it without a document: Project where the page holds more
    than one, then the three settings. `saved` is the project as it is held, null until it has been read. */
export function ReadinessPaceSettings({
  projects,
  project,
  saved,
  typed,
  errors,
  busy,
  onProject,
  onType,
}: {
  projects: ReadinessProject[];
  project: ReadinessProject;
  saved: Project | null;
  typed: PaceTyped;
  errors: PaceSaved['refused'];
  busy: boolean;
  onProject: (id: number) => void;
  onType: (setting: PaceSetting, value: string) => void;
}) {
  const laddered = project.ladder != null;
  const shared = (setting: PaceSetting) => ({
    setting,
    canEdit: saved!.canAdminister,
    value: typed[setting] ?? savedText(saved!, setting),
    error: errors[setting],
    onType,
  });

  return (
    <div className="hatch-area-dialog hatch-readiness-pace">
      {projects.length > 1 && (
        <Field label="Project">
          <select value={project.id} disabled={busy} onChange={(e) => onProject(Number(e.target.value))} aria-label="Project to pace">
            {projects.map((p) => (
              <option key={p.id} value={p.id}>
                {p.key} · {p.name}
              </option>
            ))}
          </select>
        </Field>
      )}
      {saved === null ? (
        <p className="text-muted">Loading…</p>
      ) : (
        <>
          <Setting
            {...shared('climbs')}
            lines={[climbsSentence(saved), laddered ? climbsStanding(project) : CLIMBS_NEED_A_LADDER]}
          />
          <Setting
            {...shared('allowance')}
            placeholder={saved.agentAllowanceHoldsNothing ? String(saved.agentAllowancePerDay ?? 0) : undefined}
            lines={[
              allowanceSentence(saved),
              saved.canAdminister ? ALLOWANCE_ON_THE_OWNER : null,
              laddered ? allowanceStanding(project) : ALLOWANCE_NEEDS_A_LADDER,
            ]}
          />
          <Setting {...shared('shaping')} lines={[shapingSentence(saved), shapingStanding(project)]} />
        </>
      )}
    </div>
  );
}

/** The dialog's state: new on each opening. The page holds which project it opened on, and reads itself again once a
    save has gone through, so the standing lines and the chart behind say the same. */
export function ReadinessPaceDialog({
  projects,
  projectId,
  onChanged,
  onClose,
}: {
  projects: ReadinessProject[];
  projectId: number;
  onChanged?: () => Promise<void> | void;
  onClose: () => void;
}) {
  const [chosen, setChosen] = useState(projectId);
  const [typed, setTyped] = useState<PaceTyped>(UNTOUCHED);
  const [errors, setErrors] = useState<PaceSaved['refused']>({});
  const [busy, setBusy] = useState(false);
  const [done, setDone] = useState<string | null>(null);
  const { data: held, error: loadError, reload } = useLoaded(getProjects);

  const project = projects.find((p) => p.id === chosen) ?? projects[0];
  const saved = held?.find((p) => p.id === project.id) ?? null;
  const canEdit = saved?.canAdminister === true;

  async function save() {
    if (busy || saved === null || !paceChanged(saved, typed)) return;

    setBusy(true);
    setDone(null);
    setErrors({});
    const result = await savePace(saved, typed, {
      climbs: putProjectClimbs,
      allowance: putProjectAgentAllowance,
      shaping: putProjectShaping,
    });
    if (result.saved.length > 0) await Promise.all([reload(), onChanged?.()]);
    setTyped((current) => keptAfterSave(current, result.refused));
    setErrors(result.refused);
    if (result.saved.length > 0) {
      setDone(Object.keys(result.refused).length === 0 ? 'Saved.' : 'The other changes are saved.');
    }
    setBusy(false);
  }

  const close = () => {
    if (!busy) onClose();
  };

  const foot = (
    <div className="hatch-readiness-shape-next__foot">
      {done && <p role="status">{done}</p>}
      {loadError && (
        <p className="text-danger" role="alert">
          {loadError}
        </p>
      )}
      <div className="hatch-form-actions">
        {canEdit ? (
          <>
            <Button disabled={busy} onClick={close}>
              Cancel
            </Button>
            <Button
              variant="primary"
              disabled={!paceChanged(saved!, typed)}
              aria-disabled={busy || undefined}
              onClick={() => void save()}
            >
              {busy ? 'Saving.' : 'Save'}
            </Button>
          </>
        ) : (
          <Button variant="primary" onClick={close}>
            Done
          </Button>
        )}
      </div>
    </div>
  );

  return (
    <Modal open onClose={close} title="Pace" footer={foot}>
      <ReadinessPaceSettings
        projects={projects}
        project={project}
        saved={saved}
        typed={typed}
        errors={errors}
        busy={busy}
        onProject={(id) => {
          setChosen(id);
          setTyped(UNTOUCHED);
          setErrors({});
          setDone(null);
        }}
        onType={(setting, value) => {
          setTyped((current) => ({ ...current, [setting]: value }));
          setDone(null);
        }}
      />
    </Modal>
  );
}
