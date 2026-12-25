import { Button, EmptyState, Field, PageHeader } from '@hatch/ui';
import { Link, useParams } from 'react-router-dom';
import { LadderLevelCard, ONLY_AN_OWNER } from '../components/LadderLevelCard';
import { LadderProposalCard } from '../components/LadderProposalCard';
import { HOUSE_SCALE, LADDER_CHANGED, hasLadder, ladderStamp } from '../lib/ladderEditor';
import { LEVELS, MAX_NAME, rangeWords } from '../lib/ladderScreen';
import { STAGES } from '../lib/trl';
import { useProjectLadder, type ProjectLadderState } from '../lib/useProjectLadder';
import { useProjects } from '../lib/useProjects';
import type { Project } from '../types';

const NO_SUCH_PROJECT = 'No project here has a ladder to show. It may not exist, or it is a list, which has none.';

/**
 * `/projects/:id/ladder`: a project's ladder, level by level. An owner edits one level or one stage name at a
 * time and decides the changes sessions have proposed; anyone else reads. A project setting, so it is reached
 * from the project's dialog and not from the nav.
 */
export function ProjectLadderPage() {
  const { id } = useParams();
  const { projects, loaded } = useProjects();
  const project = projects.find((p) => String(p.id) === id && p.kind !== 'list');

  if (!loaded) {
    return (
      <p className="text-muted" role="status">
        Loading…
      </p>
    );
  }
  if (!project) {
    return (
      <div className="hatch-page">
        <EmptyState message={NO_SUCH_PROJECT} action={<Link to="/projects">Back to Projects</Link>} />
      </div>
    );
  }
  return <ProjectLadderScreen project={project} />;
}

function ProjectLadderScreen({ project }: { project: Project }) {
  const state = useProjectLadder(project.id);
  return <ProjectLadderView project={project} state={state} />;
}

/** The screen for one project, given its state: what a test draws, and what the page wires to the server. */
export function ProjectLadderView({ project, state }: { project: Project; state: ProjectLadderState }) {
  const { ladder, faults } = state;
  const canEdit = project.canAdminister;
  return (
    <div className="hatch-page hatch-ladder-page">
      <PageHeader
        title="Ladder"
        description={
          <>
            {project.name} ({project.key}). A ladder says what each of the nine readiness levels means in this project.
          </>
        }
        actions={
          <>
            <Link className="hatch-ladder-link" to="/projects">
              Back to Projects
            </Link>
            <Link className="hatch-ladder-link" to="/docs/readiness#editing-a-ladder" target="_blank" rel="noreferrer">
              How a ladder is written
            </Link>
          </>
        }
      />
      {state.loadError && <p className="text-danger">{state.loadError}</p>}
      {ladder === null && state.loadError === null && <p className="text-muted">Reading the ladder.</p>}
      {ladder !== null && (
        <>
          <p className="text-muted">{ladderStamp(ladder)}</p>
          {!canEdit && <p className="text-muted">{ONLY_AN_OWNER}</p>}
          {canEdit && !hasLadder(ladder) && (
            <p className="text-muted">Saving any level or stage name writes this project's first ladder.</p>
          )}
          {faults.other.length > 0 && (
            <ul className="hatch-ladder-faults text-danger" role="alert">
              {faults.other.map((fault, i) => (
                <li key={i}>{fault}</li>
              ))}
            </ul>
          )}
          {state.stale && (
            <p className="hatch-ladder-note text-danger" role="alert">
              {LADDER_CHANGED} <Button onClick={state.reload}>Reload</Button>
            </p>
          )}
          <StageNames state={state} canEdit={canEdit} />
          <h2 className="hatch-section-title">Levels</h2>
          <div className="hatch-ladder-levels">
            {LEVELS.map((level) => (
              <LadderLevelCard
                key={level}
                level={level}
                saved={ladder.levels[String(level)]}
                draft={state.draftFor(level)}
                touched={state.touched(level)}
                canEdit={canEdit}
                saving={state.saving === `level ${level}`}
                busy={state.saving !== null}
                faults={faults.byLevel[level] ?? []}
                onChange={(draft) => state.setDraft(level, draft)}
                onSave={() => state.saveLevel(level)}
              />
            ))}
          </div>
          {canEdit && hasLadder(ladder) && (
            <p className="hatch-ladder-note">
              {HOUSE_SCALE}{' '}
              <Button variant="danger" loading={state.saving === 'clear'} disabled={state.saving !== null} onClick={state.clear}>
                Clear the ladder
              </Button>
            </p>
          )}
          <h2 className="hatch-section-title">Proposed changes</h2>
          {state.proposals === null && <p className="text-muted">Reading the proposals.</p>}
          {state.proposals?.length === 0 && <p className="text-muted">Nothing is waiting.</p>}
          {state.proposals && state.proposals.length > 0 && (
            <ul className="hatch-ladder-proposals">
              {state.proposals.map((p) => (
                <LadderProposalCard
                  key={p.id}
                  proposal={p}
                  canEdit={canEdit}
                  deciding={state.deciding}
                  refusal={state.refusals[p.id]}
                  onApprove={() => state.approve(p.id)}
                  onReject={() => state.reject(p.id)}
                />
              ))}
            </ul>
          )}
        </>
      )}
    </div>
  );
}

/** The four stage names. The nine numbers and the four ranges are the scale's, so only the words are offered. */
function StageNames({ state, canEdit }: { state: ProjectLadderState; canEdit: boolean }) {
  const { ladder } = state;
  if (ladder === null) return null;
  return (
    <>
      <h2 className="hatch-section-title">Stage names</h2>
      <p className="hatch-section-hint text-muted">
        The words this project uses for the four stages. A blank one keeps the house word.
      </p>
      <div className="hatch-ladder-stages">
        {STAGES.map((stage) => {
          const label = `${rangeWords(stage.from, stage.to)}, ${stage.id}`;
          const lines = state.faults.byStage[stage.id] ?? [];
          const saved = ladder.stages[stage.id];
          return (
            <div className="hatch-ladder-stage" key={stage.id}>
              {canEdit ? (
                <>
                  <Field label={label} hint={`${state.stageNames[stage.id]?.length ?? 0} of ${MAX_NAME}`}>
                    <input
                      value={state.stageNames[stage.id] ?? ''}
                      placeholder={stage.word}
                      onChange={(e) => state.setStageName(stage.id, e.target.value)}
                    />
                  </Field>
                  <Button
                    loading={state.saving === `stage ${stage.id}`}
                    disabled={state.saving !== null || !state.stageTouched(stage.id)}
                    onClick={() => state.saveStage(stage.id)}
                    aria-label={`Save the ${stage.id} stage name`}
                  >
                    Save
                  </Button>
                </>
              ) : (
                <p>
                  <span className="text-muted">{label}: </span>
                  {saved?.trim() ? saved : <span className="text-muted">{stage.word} (the house word)</span>}
                </p>
              )}
              {lines.length > 0 && (
                <ul className="hatch-ladder-faults text-danger" role="alert">
                  {lines.map((fault, i) => (
                    <li key={i}>{fault}</li>
                  ))}
                </ul>
              )}
            </div>
          );
        })}
      </div>
    </>
  );
}
