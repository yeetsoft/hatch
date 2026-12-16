import { Link } from 'react-router-dom';
import { ProjectMark } from '@hatch/ui';
import { BuildCheckChips } from './BuildCheckChips';
import { Command } from './Command';
import { ContributionBadge, ContributionMark } from './ContributionMark';
import { LandingChips } from './LandingChips';
import { MergeConflictChips } from './MergeConflictChips';
import { MergeHoldChip } from './MergeHoldChip';
import { MomentChip } from './MomentChip';
import { PlaybookFileChip } from './PlaybookFileChip';
import { PullRequestLink } from './PullRequestLink';
import { PullRequestStateChips } from './PullRequestStateChips';
import { TypeBadge } from './TypeBadge';
import { TrunkFixMark } from './TrunkFixMark';
import { WaitingPullRequestChip } from './WaitingPullRequest';
import { fullHref } from '../lib/basename';
import { projectLogoUrl } from '../lib/projectLogo';
import { scopedPath } from '../lib/scope';
import { useScope } from '../lib/useScope';
import type { Issue, Project } from '../types';

/**
 * The issue page's header, under the title: what this is - project, key, type,
 * parent - drawn larger and first, and everything else about it - ready, due,
 * pull request, the checks, who filed it - smaller and after.
 *
 * Rendered inside PageHeader's `description`, which is inside a `<p>`
 * (PageHeader.tsx) - so this and everything in it stays inline-category. A
 * `<div>` here would close that paragraph early.
 */
export function IssueSubheader({
  issue,
  project,
  stopped,
}: {
  issue: Issue;
  /** The issue's own project, or null while it is still loading. */
  project: Project | null;
  /** Shipped or shelved, so the due chip stops warning - see isSettled. */
  stopped: boolean;
}) {
  const { keys } = useScope();

  return (
    <span className="hatch-issue-subheader">
      <span className="hatch-issue-identity">
        <ProjectMark
          size="md"
          letters={project?.key ?? issue.projectKey}
          color={project?.color ?? null}
          icon={project?.icon ?? null}
          logoUrl={project ? projectLogoUrl(project) : null}
          title={project?.name ?? issue.projectKey}
        />
        <span className="hatch-issue-key">{issue.key}</span>
        <Command
          command={fullHref(window.location.origin, window.location.pathname, scopedPath(`/issues/${issue.key}`, keys))}
          label="Copy link"
        />
        <TypeBadge type={issue.type} />
        <TrunkFixMark fixes={issue.trunkFix} />
        {issue.contribution && (
          <>
            <ContributionMark />
            <ContributionBadge contribution={issue.contribution} />
          </>
        )}
        {issue.parentKey && <Link to={`/issues/${issue.parentKey}`}>↳ {issue.parentKey}</Link>}
      </span>
      <span className="hatch-issue-meta">
        <MomentChip kind="ready" value={issue.readyAt} expandable />
        <MomentChip kind="due" value={issue.dueAt} muted={stopped} expandable />
        <PullRequestLink url={issue.pullRequestUrl} />
        <WaitingPullRequestChip url={issue.pullRequestUrl} waiting={issue.waitingPullRequest} />
        {issue.pullRequestUrl && (
          <PullRequestStateChips
            mergeState={issue.pullRequestMergeState}
            reviewDecision={issue.pullRequestReviewDecision}
            headSha={issue.pullRequestHeadSha}
            readAt={issue.pullRequestReadAt}
          />
        )}
        <LandingChips landings={issue.landings} />
        <MergeConflictChips checks={issue.mergeChecks} />
        <BuildCheckChips checks={issue.buildChecks} />
        <PlaybookFileChip checks={issue.mergeChecks} />
        <MergeHoldChip mergeWork={issue.mergeWork} />
        <span className="text-muted">
          filed by {issue.createdBy} on {new Date(issue.createdAt).toLocaleDateString()}
        </span>
      </span>
    </span>
  );
}
