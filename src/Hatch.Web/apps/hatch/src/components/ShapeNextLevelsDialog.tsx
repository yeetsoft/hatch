import { useState } from 'react';
import { Link } from 'react-router-dom';
import { Button, Field, Modal } from '@hatch/ui';
import { labelOf } from '../lib/readinessLadder';
import { askability, lowerGoalNote, outcomeLines, previewLine, writeAsk } from '../lib/readinessShapingAsk';
import { scopedPath } from '../lib/scope';
import type { AreaShapeOutcome, ReadinessProject } from '../types';

/** The ids of the ticked areas that may still be asked for, in the page's order: a re-read may have made one of them
    something that may not. */
function askedIds(project: ReadinessProject, ticked: ReadonlySet<number>): number[] {
  const label = labelOf(project.ladder);
  return project.areas.filter((a) => ticked.has(a.id) && askability(a, label).kind === 'askable').map((a) => a.id);
}

/** One project's areas in the page's order, each with a tick box and the level its drafts would start above. One that
    cannot be asked for is unticked and disabled, and says why. */
function Areas({
  project,
  ticked,
  busy,
  onTick,
}: {
  project: ReadinessProject;
  ticked: ReadonlySet<number>;
  busy: boolean;
  onTick: (id: number, on: boolean) => void;
}) {
  const label = labelOf(project.ladder);

  return (
    <fieldset className="hatch-readiness-download__areas">
      <legend>Areas</legend>
      {project.areas.length === 0 ? (
        <p className="text-muted">This project has no area yet.</p>
      ) : (
        project.areas.map((area) => {
          const ask = askability(area, label);
          const askable = ask.kind === 'askable';
          const note = lowerGoalNote(area, label);
          const classes = ['hatch-readiness-download__area', 'hatch-readiness-shape-next__area'];
          if (area.parentId !== null) classes.push('hatch-readiness-download__area--under');

          return (
            <label key={area.id} className={classes.join(' ')}>
              <input
                type="checkbox"
                checked={askable && ticked.has(area.id)}
                disabled={!askable || busy}
                onChange={(e) => onTick(area.id, e.target.checked)}
              />
              <span className="hatch-readiness-shape-next__text">
                <span>{area.name}</span>
                <span className="hatch-readiness-shape-next__line">
                  {ask.kind === 'askable' ? `drafts start above ${label} ${ask.from}` : ask.why}
                </span>
                {note && <span className="hatch-readiness-shape-next__line">{note}</span>}
              </span>
            </label>
          );
        })
      )}
    </fieldset>
  );
}

/** What the press did: what was filed, with a link to each ticket, what waits and why, and what was refused. */
function Result({
  project,
  outcomes,
  scopeKeys,
}: {
  project: ReadinessProject;
  outcomes: AreaShapeOutcome[];
  scopeKeys: string[];
}) {
  const lines = outcomeLines(outcomes, project.areas);

  return (
    <div className="hatch-readiness-shape-next__result" role="status">
      {lines.filed.length > 0 && (
        <section>
          <h4 className="hatch-readiness-detail__heading">Filed</h4>
          <ul>
            {lines.filed.map((line) => (
              <li key={line.areaId}>
                {line.name}{' '}
                <Link className="hatch-readiness-shape-next__key" to={scopedPath(`/issues/${line.issueKey}`, scopeKeys)}>
                  {line.issueKey}
                </Link>
              </li>
            ))}
          </ul>
        </section>
      )}
      {lines.waiting.length > 0 && (
        <section>
          <h4 className="hatch-readiness-detail__heading">Waiting</h4>
          {lines.waitingWhy && <p className="text-muted">{lines.waitingWhy}</p>}
          <ul>
            {lines.waiting.map((line) => (
              <li key={line.areaId}>{line.name}</li>
            ))}
          </ul>
        </section>
      )}
      {lines.refused.length > 0 && (
        <section>
          <h4 className="hatch-readiness-detail__heading">Refused</h4>
          <ul>
            {lines.refused.map((line) => (
              <li key={line.areaId}>
                {line.name}: {line.why}
              </li>
            ))}
          </ul>
        </section>
      )}
    </div>
  );
}

/** The dialog drawn from props, so a test can render it without a document: Project where the page holds more than
    one, the areas, then in the foot - which stays in reach however long the list is - what the press will do, the
    server's sentence where it refused, and the presses. Given `outcomes`, what was done stands in place of the choices.
    While the ask is on its way every control waits; the press is only marked so, which keeps the focus on it. */
export function ShapeNextLevelsView({
  projects,
  project,
  ticked,
  busy,
  refusal,
  outcomes,
  scopeKeys,
  onProject,
  onTick,
  onAsk,
  onClose,
}: {
  projects: ReadinessProject[];
  project: ReadinessProject;
  ticked: ReadonlySet<number>;
  busy: boolean;
  refusal: string | null;
  outcomes: AreaShapeOutcome[] | null;
  /** The tab's scope, for the links to the tickets. */
  scopeKeys: string[];
  onProject: (id: number) => void;
  onTick: (id: number, on: boolean) => void;
  onAsk: () => void;
  onClose: () => void;
}) {
  const count = askedIds(project, ticked).length;
  const preview = previewLine(count, project.shaping);

  const foot =
    outcomes !== null ? (
      <div className="hatch-form-actions">
        <Button variant="primary" autoFocus onClick={onClose}>
          Done
        </Button>
      </div>
    ) : (
      <div className="hatch-readiness-shape-next__foot">
        {preview && <p className="hatch-readiness-shape-next__preview">{preview}</p>}
        {refusal && (
          <p className="text-danger" role="alert">
            {refusal}
          </p>
        )}
        <div className="hatch-form-actions">
          <Button disabled={busy} onClick={onClose}>
            Cancel
          </Button>
          <Button variant="primary" disabled={count === 0} aria-disabled={busy || undefined} onClick={onAsk}>
            {busy ? 'Asking.' : 'Shape the next levels'}
          </Button>
        </div>
      </div>
    );

  return (
    <Modal open onClose={onClose} title="Shape the next levels" footer={foot}>
      <div className="hatch-area-dialog hatch-readiness-shape-next">
        {outcomes !== null ? (
          <Result project={project} outcomes={outcomes} scopeKeys={scopeKeys} />
        ) : (
          <>
            {projects.length > 1 && (
              <Field label="Project">
                <select
                  value={project.id}
                  disabled={busy}
                  onChange={(e) => onProject(Number(e.target.value))}
                  aria-label="Project to shape"
                >
                  {projects.map((p) => (
                    <option key={p.id} value={p.id}>
                      {p.key} · {p.name}
                    </option>
                  ))}
                </select>
              </Field>
            )}
            <Areas project={project} ticked={ticked} busy={busy} onTick={onTick} />
          </>
        )}
      </div>
    </Modal>
  );
}

/** The dialog's state: new on each opening. `areaId` is the area it was opened from, ticked; opened from the page's
    heading there is none. The page holds it, so what a press did stays up while the page is read again. */
export function ShapeNextLevelsDialog({
  projects,
  projectId,
  areaId,
  scopeKeys,
  onChanged,
  onClose,
}: {
  projects: ReadinessProject[];
  projectId: number;
  areaId?: number;
  scopeKeys: string[];
  /** Reads the page again once the ask has gone through. */
  onChanged: () => Promise<void> | void;
  onClose: () => void;
}) {
  const [chosen, setChosen] = useState(projectId);
  const [ticked, setTicked] = useState<ReadonlySet<number>>(() => new Set(areaId === undefined ? [] : [areaId]));
  const [busy, setBusy] = useState(false);
  const [refusal, setRefusal] = useState<string | null>(null);
  const [outcomes, setOutcomes] = useState<AreaShapeOutcome[] | null>(null);

  const project = projects.find((p) => p.id === chosen) ?? projects[0];

  async function ask() {
    const ids = askedIds(project, ticked);
    if (busy || ids.length === 0) return;

    setBusy(true);
    setRefusal(null);
    const answer = await writeAsk(project.id, ids);
    setBusy(false);
    if (answer.refusal !== null) {
      setRefusal(answer.refusal);
      return;
    }
    setOutcomes(answer.outcomes);
    await onChanged();
  }

  return (
    <ShapeNextLevelsView
      projects={projects}
      project={project}
      ticked={ticked}
      busy={busy}
      refusal={refusal}
      outcomes={outcomes}
      scopeKeys={scopeKeys}
      onProject={(id) => {
        setChosen(id);
        setTicked(new Set());
        setRefusal(null);
      }}
      onTick={(id, on) =>
        setTicked((current) => {
          const next = new Set(current);
          if (on) next.add(id);
          else next.delete(id);
          return next;
        })
      }
      onAsk={() => void ask()}
      onClose={() => {
        if (!busy) onClose();
      }}
    />
  );
}
