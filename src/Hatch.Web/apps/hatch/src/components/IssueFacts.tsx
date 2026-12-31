import { Link } from 'react-router-dom';
import { Field, ProjectMark } from '@hatch/ui';
import { assigneeFact, effortFact, modelFact, pickFact, wipLimitFact } from '../lib/issueFacts';
import { dangerousFact } from '../lib/dangerous';
import { designStateFact } from '../lib/design';
import { humanWorkFact, keepsRunnersOff } from '../lib/humanWork';
import { inheritedSentences } from '../lib/inherited';
import { localModelFact } from '../lib/localModel';
import { projectLogoUrl } from '../lib/projectLogo';
import { omissionsFact } from '../lib/runnerOmissions';
import { runnerTagsSentence } from '../lib/runnerTags';
import { wipLimitLabel } from '../lib/wip';
import { MomentChip } from './MomentChip';
import { PullRequestLink } from './PullRequestLink';
import { TypeBadge } from './TypeBadge';
import { WaitingPullRequestFact } from './WaitingPullRequest';
import { LEGAL_PARENT_TYPES, runsChildren } from '../types';
import type { Issue, Project } from '../types';

/**
 * The primary-info card's read mode - every one of its fields as
 * text, a badge or a mark, and nothing in the tab order except a Parent link
 * and a PullRequestLink (see HA-334's own Done list: §6.2/§6.3's test pins
 * no `<select>`, no `<input>`, no `<button>`, and says nothing about `<a>`,
 * because a link does not write anything).
 *
 * `stopped` is handed down rather than recomputed - `IssuePage.tsx`'s own
 * `isSettled(...)` - so Due's muting can never disagree with the status bar
 * above it.
 */
export function IssueFacts({ issue, project, stopped }: { issue: Issue; project: Project | null; stopped: boolean }) {
  const { pull } = inheritedSentences(issue, issue.projectKey);

  return (
    <div className="hatch-issue-controls">
      <Field label="Type" as="div">
        <TypeBadge type={issue.type} />
      </Field>

      <Field label="Project" as="div">
        <span className="hatch-issue-project">
          <ProjectMark
            size="sm"
            letters={project?.key ?? issue.projectKey}
            color={project?.color ?? null}
            icon={project?.icon ?? null}
            logoUrl={project ? projectLogoUrl(project) : null}
            title={project?.name ?? issue.projectKey}
          />
          {project?.name ?? issue.projectKey}
        </span>
      </Field>

      {LEGAL_PARENT_TYPES[issue.type].length > 0 && (
        <Field label="Parent" as="div">
          {issue.parentKey ? <Link to={`/issues/${issue.parentKey}`}>{issue.parentKey}</Link> : <span className="text-muted">—</span>}
          {pull && <span className="text-muted"> · {pull}</span>}
        </Field>
      )}

      <Field label="Assignee" as="div">
        {assigneeFact(issue.assignee)}
      </Field>

      {issue.runnerTags.length > 0 && (
        <Field label="Runner tags" as="div">
          {runnerTagsSentence(issue.runnerTags)}
        </Field>
      )}

      {issue.dangerous && (
        <Field label="Dangerous" as="div">
          {dangerousFact(issue.dangerous, issue.dangerousFrom)}
        </Field>
      )}

      {issue.omittedRunners.length > 0 && (
        <Field label="Omitted runners" as="div">
          {omissionsFact(issue.omittedRunners)}
        </Field>
      )}

      {/* Not `expandable`: that draws the chip as a <button>, which is a
          second focusable press this card is not supposed to carry in read
          mode (§6.2/§6.3) - the subheader's own use of it, above this card,
          is a different question since nothing there toggles an edit. */}
      <Field label="Ready" as="div">
        {issue.readyAt ? <MomentChip kind="ready" value={issue.readyAt} /> : <span className="text-muted">—</span>}
      </Field>

      <Field label="Due" as="div">
        {issue.dueAt ? <MomentChip kind="due" value={issue.dueAt} muted={stopped} /> : <span className="text-muted">—</span>}
      </Field>

      <Field label="Pull request" as="div">
        {issue.pullRequestUrl ? (
          <PullRequestLink url={issue.pullRequestUrl} />
        ) : (
          <WaitingPullRequestFact url={issue.pullRequestUrl} waiting={issue.waitingPullRequest} />
        )}
      </Field>

      {/* The read view only reports the declaration: it is set from the edit
          view's NoCodeField, or by `hatch pr --none`. */}
      {issue.noCode && (
        <Field label="No code" as="div">
          Finished with no code: {issue.noCode}
        </Field>
      )}

      <Field label="Model" as="div">
        {modelFact(issue.modelOverride)}
      </Field>

      <Field label="Effort" as="div">
        {effortFact(issue.effortOverride)}
      </Field>

      <Field label="Planning pick" as="div">
        {pickFact(issue.planningModel, issue.planningEffort, issue.planningPickBy)}
      </Field>

      <Field label="Coding pick" as="div">
        {pickFact(issue.codingModel, issue.codingEffort, issue.codingPickBy)}
      </Field>

      {issue.localModel !== 'none' && (
        <Field label="Local model" as="div">
          {localModelFact(issue.localModel, issue.localModelFrom)}
        </Field>
      )}

      {keepsRunnersOff(issue.humanWork) && (
        <Field label="Human work" as="div">
          {humanWorkFact(issue.humanWork, issue.humanWorkFrom)}
        </Field>
      )}

      {issue.design && (
        <Field label="Design" as="div">
          {designStateFact(issue.designDoneAt)}
        </Field>
      )}

      {runsChildren(issue.type, issue.childKeys.length > 0 || !!issue.childBeyondScope) && (
        <Field label={wipLimitLabel(issue.type)} as="div">
          {wipLimitFact(issue.wipLimit)}
        </Field>
      )}
    </div>
  );
}
