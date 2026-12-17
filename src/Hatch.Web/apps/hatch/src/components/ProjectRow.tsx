import { Button, ProjectMark } from '@hatch/ui';
import { countLabel } from '../lib/knownFailures';
import { hasOwner } from '../lib/projectMembers';
import { projectLogoUrl } from '../lib/projectLogo';
import type { Project } from '../types';

/**
 * One project's row in `ProjectsPage`'s table: the facts, and the actions that
 * open `ProjectEditDialog`, the delete-confirm modal or the known failures
 * dialog. Pure and presentational - the page owns the state these open, and
 * the count of known failures comes in as `failureCount`.
 */
export function ProjectRow({
  project,
  onEdit,
  onDelete,
  onClaim,
  failureCount,
  onFailures,
}: {
  project: Project;
  /** Active known failures the project holds; null while the read is pending or failed. */
  failureCount: number | null;
  onFailures: () => void;
  onEdit: () => void;
  onDelete: () => void;
  onClaim: () => void;
}) {
  return (
    <tr>
      <td>
        <ProjectMark
          size="sm"
          letters={project.key}
          color={project.color}
          icon={project.icon}
          logoUrl={projectLogoUrl(project)}
          title={project.name}
        />
        <code>{project.key}</code>
      </td>
      <td>{project.name}</td>
      <td>{project.issueCount}</td>
      <td>
        {project.repositories.length}
        {project.repositories.length > 0 && (
          <> <span className="text-muted">{project.repositories[0].canonical}</span></>
        )}
      </td>
      <td>
        <DecisionsCell project={project} />
      </td>
      <td>
        <Button
          onClick={onFailures}
          aria-label={failureCount === null ? 'Known failures' : `Known failures: ${failureCount}`}
        >
          {countLabel(failureCount)}
        </Button>
      </td>
      <td>
        <div className="hatch-row-actions">
          {!hasOwner(project.members) && <Button onClick={onClaim}>Claim</Button>}
          <Button onClick={onEdit}>Edit</Button>
          <Button variant="danger" disabled={project.issueCount > 0} onClick={onDelete}>
            Delete
          </Button>
        </div>
      </td>
    </tr>
  );
}

/** A project's decisions limit: how many it owes of how many it may, and who set it, or that there is none. */
function DecisionsCell({ project }: { project: Project }) {
  const limit = project.decisionsLimit ?? null;
  if (limit === null) return <span className="text-muted">No limit</span>;

  const owed = project.decisionsOwed ?? null;
  const setBy = project.decisionsLimitBy;
  const setAt = project.decisionsLimitAt;
  return (
    <>
      {owed === null ? `Decisions limit: ${limit}` : `Decisions: ${owed} of ${limit} owed`}
      {(setBy || setAt) && (
        <div className="text-muted">
          set by {setBy ?? 'unknown'} on {setAt ? new Date(setAt).toLocaleDateString() : 'an unknown date'}
        </div>
      )}
    </>
  );
}
