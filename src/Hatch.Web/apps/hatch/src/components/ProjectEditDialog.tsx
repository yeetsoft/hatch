import { useEffect, useId, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { Button, Field, Modal, ProjectMark, safeColor } from '@hatch/ui';
import {
  claimProject,
  deleteProjectLogo,
  deleteProjectMember,
  fileProjectReflection,
  getAssignees,
  getChangelogFiles,
  getDependencyFiles,
  getProjectLadder,
  getPeople,
  getStatuses,
  patchProject,
  putProjectBindsTracker,
  putProjectCheckApprovesMerge,
  putProjectNoCodeCloses,
  putProjectRunnersWorkContributions,
  putProjectFilesContributions,
  putProjectAllowsUnsignedCommits,
  putProjectKeysPickModels,
  putProjectDecisionsLimit,
  putProjectShaping,
  putProjectClimbs,
  putProjectAgentAllowance,
  putProjectQuestionClock,
  putProjectFeed,
  putProjectScreening,
  getProjectFeeds,
  getProjectScreenings,
  putProjectOnePrPolicy,
  putProjectStoriesOnEpics,
  putProjectLanding,
  putProjectLogo,
  putProjectMember,
  putProjectPlaybooksSource,
  putProjectPriority,
  putProjectReflection,
  putProjectRepositories,
  putProjectRunnerTags,
} from '../api/client';
import { message } from '../lib/errors';
import { boardColumns } from '../lib/columns';
import {
  AGENT_ALLOWANCE_HOLDS_NOTHING,
  agentAllowanceSentence,
  feedSentence,
  feedStandingSentence,
  screeningStandingSentence,
  shapingSentence,
} from '../lib/feedSentence';
import { feedColumnChoices, suggestedFeedColumns } from '../lib/feedColumns';
import { changelogSentence } from '../lib/changelogFiles';
import { declarationSentence, fileForRepository, invalidSentence } from '../lib/dependencyFiles';
import { fileReflection } from '../lib/projectReflect';
import {
  openProjectDraft,
  projectBindsTrackerDiff,
  projectCheckApprovesMergeDiff,
  projectNoCodeClosesDiff,
  projectRunnersWorkContributionsDiff,
  projectFilesContributionsDiff,
  projectAllowsUnsignedCommitsDiff,
  projectKeysPickModelsDiff,
  projectDecisionsLimitDiff,
  projectShapingDiff,
  projectClimbsDiff,
  projectAgentAllowanceDiff,
  DEFAULT_AREAS_CLIMBING_AT_ONCE,
  projectQuestionClockDiff,
  projectFeedDiff,
  projectScreeningDiff,
  screeningWaitsForPerson,
  projectOnePrPolicyDiff,
  projectStoriesOnEpicsDiff,
  projectDraftDiff,
  projectDraftKeyObjection,
  projectPriorityDiff,
  projectLandingDiff,
  projectReflectionDiff,
  reflectionWaitsForPerson,
  projectRepoSourcedDiff,
  projectRunnerTagsDiff,
  type ProjectDraft,
} from '../lib/projectDraft';
import { hasLadder } from '../lib/ladderEditor';
import { levelAfterPress } from '../lib/projectLevel';
import { runnerTagsSentence } from '../lib/runnerTags';
import { memberAwayText } from '../lib/awayUntil';
import { questionWaitsSentence, type QuestionLevel, type Wait, type WaitUnit } from '../lib/questionWaits';
import {
  hasOwner,
  openProjectMembersDraft,
  preApprovalObjection,
  projectMembersDiff,
  removeObjection,
  reroled,
  roleObjection,
  withForgeLogin,
  withMember,
  withoutMember,
  withPreApproval,
  type ProjectMembersDraft,
} from '../lib/projectMembers';
import { projectLogoUrl } from '../lib/projectLogo';
import { pullRequestWords } from '../lib/pullRequest';
import { hasMergeColumn } from '../lib/protectedColumns';
import { moved, repositoryObjection, withoutRemote, withRemote } from '../lib/repositories';
import { savedThenClose } from '../lib/savedThenClose';
import { useLoaded } from '../lib/useLoaded';
import { PLAYBOOK_EFFORTS, PLAYBOOK_MODELS } from '../types';
import type { Project, ProjectLadder, ProjectPriority } from '../types';
import { Choice } from './Choice';
import { LevelButton } from './LevelButton';
import { PreApprovalControl } from './PreApprovalControl';
import { ProjectFeedControls } from './ProjectFeedControls';
import { ProjectFeedStanding } from './ProjectFeedStanding';
import { PriorityControl } from './PriorityControl';
import { ProjectIconPicker } from './ProjectIconPicker';
import { ProjectKeyField } from './ProjectKeyField';
import { ProjectClimbsControls } from './ProjectClimbsControls';
import { ProjectLogoField, type LogoPending } from './ProjectLogoField';
import { RunnerTagsField } from './RunnerTagsField';

/**
 * The edit modal: name, key (with its speed bump) and the repositories list,
 * all held in one draft and sent as at most two requests on Save - see
 * lib/projectDraft.ts for the diff this computes against.
 *
 * Stays open on error, the CloseSubtreeDialog/WipOverrideDialog convention
 * rather than RekeyDialog's today - the draft is worth keeping around for a
 * retry, and the parent's own error state is never involved.
 */
export function ProjectEditDialog({
  project,
  onClose,
  onSaved,
}: {
  project: Project | null;
  onClose: () => void;
  onSaved: () => void | Promise<void>;
}) {
  const [draft, setDraft] = useState<ProjectDraft | null>(null);
  const [membersDraft, setMembersDraft] = useState<ProjectMembersDraft | null>(null);
  const [personPick, setPersonPick] = useState('');
  const [colorDraft, setColorDraft] = useState(safeColor(null));
  const [confirmation, setConfirmation] = useState('');
  const [remote, setRemote] = useState('');
  const [baseBranch, setBaseBranch] = useState('');
  const [logoPending, setLogoPending] = useState<LogoPending>(null);
  const [level, setLevel] = useState<ProjectPriority>('normal');
  const [saving, setSaving] = useState(false);
  const [claiming, setClaiming] = useState(false);
  const [reflecting, setReflecting] = useState(false);
  const [reflectError, setReflectError] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  // The server's own sentence for a refused question wait, drawn beside the waits.
  const [clockError, setClockError] = useState<string | null>(null);
  // The same, for a refused number of areas climbing at once.
  const [climbsError, setClimbsError] = useState<string | null>(null);
  const [agentAllowanceError, setAgentAllowanceError] = useState<string | null>(null);
  const landingName = useId();
  const policyName = useId();
  const clockLevelName = useId();
  const navigate = useNavigate();

  const { data: people } = useLoaded(getPeople);
  const { data: directory } = useLoaded(getAssignees);
  const { data: statuses } = useLoaded(getStatuses);
  const { data: dependencyFiles } = useLoaded(getDependencyFiles);
  const { data: changelogFiles } = useLoaded(getChangelogFiles);
  const { data: feeds, reload: reloadFeeds } = useLoaded(getProjectFeeds);
  const { data: screenings, reload: reloadScreenings } = useLoaded(getProjectScreenings);
  // The ladder is read only to say whether the project has one, for the allowance hint; it is edited on its own
  // screen. A list has no ladder, so it reads none.
  const ladderProjectId = project && project.kind !== 'list' ? project.id : null;
  const [ladderRead, setLadderRead] = useState<{ projectId: number; ladder: ProjectLadder } | null>(null);
  useEffect(() => {
    if (ladderProjectId === null) return;
    let live = true;
    getProjectLadder(ladderProjectId)
      .then((read) => {
        if (live) setLadderRead({ projectId: ladderProjectId, ladder: read });
      })
      .catch(() => {
        // The hint then says nothing about a missing ladder; the screen itself reads it again.
      });
    return () => {
      live = false;
    };
  }, [ladderProjectId]);

  // Reset whenever a different project is picked, so a half-typed
  // confirmation and a stale draft cannot be carried from one project to
  // another - the same idiom RekeyDialog uses today for its own fields.
  // Closing forgets the project too, so reopening the same one starts from
  // what was saved rather than from the draft and baseline of the last open -
  // else a second Save re-sends every field the first one already wrote.
  const [opened, setOpened] = useState<number | null>(null);
  if (!project && opened !== null) setOpened(null);
  if (project && project.id !== opened) {
    setOpened(project.id);
    setDraft(openProjectDraft(project));
    setMembersDraft(openProjectMembersDraft(project));
    setPersonPick('');
    setColorDraft(safeColor(project.color));
    setConfirmation('');
    setRemote('');
    setBaseBranch('');
    setLogoPending(null);
    setLevel(project.priority);
    setError(null);
    setReflectError(null);
    setClockError(null);
    setClimbsError(null);
    setAgentAllowanceError(null);
  }

  if (!project || !draft || !membersDraft) return <Modal open={false} onClose={onClose} title="" />;

  const objection = projectDraftKeyObjection(draft, confirmation);
  const list = draft.repositories;
  const members = membersDraft.members;
  const availablePeople = (people ?? []).filter((person) => !members.some((m) => m.personId === person.id));

  function write(next: typeof list) {
    setDraft((d) => d && { ...d, repositories: next });
  }

  // What a runner has read of a bound repository's declaration. Resolved from
  // the saved project, not the draft: the draft has no canonical, and a remote
  // added this session has nothing stored to look up yet.
  function declaration(remote: string) {
    const original = project!.repositories.find((r) => r.remote === remote);
    if (!original) return null;
    const files = dependencyFiles?.files ?? [];
    const row = fileForRepository(original, files);
    if (row === null) {
      // More than one trunk read and no base branch to choose between them:
      // something has been read, so "not read yet" would be untrue.
      if (files.some((f) => f.canonical === original.canonical)) return null;
      return <span className="text-muted">no runner has read its declaration yet</span>;
    }
    if (row.state === 'parsed') return <span className="text-muted">{declarationSentence(row)}</span>;
    if (row.state !== 'invalid') return null;
    return (
      <>
        <span className="text-muted">{invalidSentence(row)}</span>
        {row.url !== null && (
          <a className="hatch-chip hatch-chip-link" href={row.url} target="_blank" rel="noreferrer noopener">
            <span className="hatch-chip-kind">File</span>
            {pullRequestWords(row.url)}
          </a>
        )}
      </>
    );
  }

  // What a runner has read of the changelog file on a repository that writes
  // one, resolved from the saved project for the same reason declaration() is:
  // a box just ticked has nothing stored yet, and shows nothing.
  function changelogStatus(remote: string) {
    const original = project!.repositories.find((r) => r.remote === remote);
    if (!original?.changelog) return null;
    const files = changelogFiles?.files ?? [];
    const row = fileForRepository(original, files);
    if (row === null) {
      if (files.some((f) => f.canonical === original.canonical)) return null;
      return <span className="text-muted">no runner has read its changelog yet</span>;
    }
    return (
      <>
        <span className="text-muted">{changelogSentence(row)}</span>
        {row.state === 'foreign' && row.url !== null && (
          <a className="hatch-chip hatch-chip-link" href={row.url} target="_blank" rel="noreferrer noopener">
            <span className="hatch-chip-kind">File</span>
            {pullRequestWords(row.url)}
          </a>
        )}
      </>
    );
  }

  function writeMembers(next: typeof members) {
    setMembersDraft((d) => d && { ...d, members: next });
  }

  function addMember() {
    const person = availablePeople.find((p) => p.id === personPick);
    if (!person) return;
    writeMembers(withMember(members, person, 'approver'));
    setPersonPick('');
  }

  function add() {
    write(withRemote(list, { remote: remote.trim(), baseBranch: baseBranch.trim() || null, changelog: false }));
    setRemote('');
    setBaseBranch('');
  }

  function writeWaits(next: Partial<NonNullable<ProjectDraft['questionWaits']>>) {
    setDraft((d) => (d && d.questionWaits ? { ...d, questionWaits: { ...d.questionWaits, ...next } } : d));
  }

  async function save() {
    const diff = projectDraftDiff(draft!);
    const landingDiff = projectLandingDiff(draft!);
    const repoSourcedDiff = projectRepoSourcedDiff(draft!);
    const bindsTrackerDiff = projectBindsTrackerDiff(draft!);
    const checkApprovesMergeDiff = projectCheckApprovesMergeDiff(draft!);
    const noCodeClosesDiff = projectNoCodeClosesDiff(draft!);
    const runnersWorkContributionsDiff = projectRunnersWorkContributionsDiff(draft!);
    const filesContributionsDiff = projectFilesContributionsDiff(draft!);
    const allowsUnsignedCommitsDiff = projectAllowsUnsignedCommitsDiff(draft!);
    const keysPickModelsDiff = projectKeysPickModelsDiff(draft!);
    const decisionsLimitDiff = projectDecisionsLimitDiff(draft!);
    const questionClockDiff = projectQuestionClockDiff(draft!);
    const onePrPolicyDiff = projectOnePrPolicyDiff(draft!);
    const storiesOnEpicsDiff = projectStoriesOnEpicsDiff(draft!);
    const reflectionDiff = projectReflectionDiff(draft!);
    const feedDiff = projectFeedDiff(draft!);
    const screeningDiff = projectScreeningDiff(draft!);
    const shapingDiff = projectShapingDiff(draft!);
    const climbsDiff = projectClimbsDiff(draft!);
    const agentAllowanceDiff = projectAgentAllowanceDiff(draft!);
    const runnerTagsDiff = projectRunnerTagsDiff(draft!);
    const levelDiff = projectPriorityDiff(level, project!);
    const membersDiff = projectMembersDiff(membersDraft!);
    if (
      diff.patch === null &&
      diff.repositories === null &&
      landingDiff === null &&
      repoSourcedDiff === null &&
      bindsTrackerDiff === null &&
      checkApprovesMergeDiff === null &&
      noCodeClosesDiff === null &&
      runnersWorkContributionsDiff === null &&
      filesContributionsDiff === null &&
      allowsUnsignedCommitsDiff === null &&
      keysPickModelsDiff === null &&
      decisionsLimitDiff === null &&
      questionClockDiff === null &&
      onePrPolicyDiff === null &&
      storiesOnEpicsDiff === null &&
      reflectionDiff === null &&
      feedDiff === null &&
      screeningDiff === null &&
      shapingDiff === null &&
      climbsDiff === null &&
      agentAllowanceDiff === null &&
      runnerTagsDiff === null &&
      levelDiff === null &&
      logoPending === null &&
      membersDiff.puts.length === 0 &&
      membersDiff.deletes.length === 0
    ) {
      onClose();
      return;
    }

    setSaving(true);
    setClockError(null);
    setClimbsError(null);
    setAgentAllowanceError(null);
    try {
      // The question waits go second, for the same reason: a refusal writes nothing else, and the waits keep what was typed.
      if (questionClockDiff !== null) {
        try {
          await putProjectQuestionClock(project!.id, questionClockDiff);
        } catch (err) {
          setClockError(message(err));
          setError('The question waits were not saved. See beside them.');
          return;
        }
      }
      // A refusal here stops the rest too, so later settings are not left half saved.
      if (climbsDiff !== null) {
        try {
          await putProjectClimbs(project!.id, climbsDiff);
        } catch (err) {
          setClimbsError(message(err));
          setError('The areas climbing at once was not saved. See beside it.');
          return;
        }
      }
      // The same for the agent allowance, whose box is far below where the dialog's own error is drawn.
      if (agentAllowanceDiff !== null) {
        try {
          await putProjectAgentAllowance(project!.id, agentAllowanceDiff);
        } catch (err) {
          setAgentAllowanceError(message(err));
          setError('The agent allowance was not saved. See beside it.');
          return;
        }
      }
      if (diff.patch !== null) await patchProject(project!.id, diff.patch);
      if (diff.repositories !== null) await putProjectRepositories(project!.id, diff.repositories);
      if (landingDiff !== null) await putProjectLanding(project!.id, landingDiff);
      if (onePrPolicyDiff !== null) await putProjectOnePrPolicy(project!.id, onePrPolicyDiff);
      if (repoSourcedDiff !== null) await putProjectPlaybooksSource(project!.id, repoSourcedDiff);
      if (bindsTrackerDiff !== null) await putProjectBindsTracker(project!.id, bindsTrackerDiff);
      if (checkApprovesMergeDiff !== null) await putProjectCheckApprovesMerge(project!.id, checkApprovesMergeDiff);
      if (noCodeClosesDiff !== null) await putProjectNoCodeCloses(project!.id, noCodeClosesDiff);
      if (runnersWorkContributionsDiff !== null)
        await putProjectRunnersWorkContributions(project!.id, runnersWorkContributionsDiff);
      if (filesContributionsDiff !== null) await putProjectFilesContributions(project!.id, filesContributionsDiff);
      if (allowsUnsignedCommitsDiff !== null)
        await putProjectAllowsUnsignedCommits(project!.id, allowsUnsignedCommitsDiff);
      if (keysPickModelsDiff !== null) await putProjectKeysPickModels(project!.id, keysPickModelsDiff);
      if (decisionsLimitDiff !== null) await putProjectDecisionsLimit(project!.id, decisionsLimitDiff);
      if (storiesOnEpicsDiff !== null) await putProjectStoriesOnEpics(project!.id, storiesOnEpicsDiff);
      if (reflectionDiff !== null) await putProjectReflection(project!.id, reflectionDiff.cadenceDays);
      if (feedDiff !== null) {
        await putProjectFeed(project!.id, feedDiff);
        reloadFeeds();
      }
      if (screeningDiff !== null) await putProjectScreening(project!.id, screeningDiff);
      if (shapingDiff !== null) await putProjectShaping(project!.id, shapingDiff);
      reloadScreenings();
      if (runnerTagsDiff !== null) await putProjectRunnerTags(project!.id, runnerTagsDiff);
      if (levelDiff !== null) await putProjectPriority(project!.id, levelDiff);
      for (const put of membersDiff.puts) {
        await putProjectMember(project!.id, put.personId, put.role, {
          forgeLogin: put.forgeLogin,
          preApprovesPullRequests: put.preApprovesPullRequests,
        });
      }
      for (const personId of membersDiff.deletes) await deleteProjectMember(project!.id, personId);
      if (logoPending === 'removed') await deleteProjectLogo(project!.id);
      else if (logoPending !== null) await putProjectLogo(project!.id, logoPending.blob);
      setError(null);
      await savedThenClose(onSaved, onClose);
    } catch (err) {
      setError(message(err));
    } finally {
      setSaving(false);
    }
  }

  async function claim() {
    setClaiming(true);
    try {
      await claimProject(project!.id);
      setError(null);
      await savedThenClose(onSaved, onClose);
    } catch (err) {
      setError(message(err));
    } finally {
      setClaiming(false);
    }
  }

  async function reflectNow() {
    setReflecting(true);
    try {
      const result = await fileReflection(project!.id, fileProjectReflection);
      if (result.ok) {
        onClose();
        navigate(`/issues/${result.issue.key}`);
      } else {
        setReflectError(result.error);
      }
    } finally {
      setReflecting(false);
    }
  }

  return (
    <Modal
      open
      onClose={onClose}
      title={`Edit ${project.key}`}
      footer={
        <div className="hatch-form-actions">
          <Button onClick={onClose}>Cancel</Button>
          <Button variant="primary" loading={saving} disabled={objection !== null} onClick={() => void save()}>
            Save
          </Button>
        </div>
      }
    >
      <div className="hatch-form">
        <ProjectMark
          size="lg"
          letters={draft.key}
          color={draft.color}
          icon={draft.icon}
          logoUrl={logoPending === 'removed' ? null : logoPending ? logoPending.previewUrl : projectLogoUrl(project)}
          title={draft.name || draft.key}
        />

        {error && <p className="text-danger">{error}</p>}

        <div className="hatch-field-grid">
          <Field label="Name">
            <input value={draft.name} onChange={(e) => setDraft((d) => d && { ...d, name: e.target.value })} />
          </Field>
          <ProjectKeyField
            knownKey={draft.known.key}
            value={draft.key}
            onChange={(next) => setDraft((d) => d && { ...d, key: next })}
            confirmation={confirmation}
            onConfirmationChange={setConfirmation}
          />
          <Field label="Colour">
            <div className="hatch-color-cell">
              <input
                type="color"
                value={colorDraft}
                aria-label="Colour"
                onChange={(e) => setColorDraft(e.target.value)}
                onBlur={() => {
                  if (colorDraft !== safeColor(draft.color)) setDraft((d) => d && { ...d, color: colorDraft });
                }}
              />
              <Button
                onClick={() => {
                  setDraft((d) => d && { ...d, color: null });
                  setColorDraft(safeColor(null));
                }}
              >
                Clear
              </Button>
            </div>
          </Field>
        </div>

        <h2 className="hatch-section-title">Icon</h2>
        <ProjectIconPicker
          value={draft.icon}
          color={draft.color}
          onChange={(icon) => setDraft((d) => d && { ...d, icon })}
        />

        <ProjectLogoField key={project.id} logoUpdatedAt={project.logoUpdatedAt} onChange={setLogoPending} />

        <h2 className="hatch-section-title">Repositories</h2>
        {list.length === 0 && <p className="text-muted">No repositories.</p>}
        {list.map((repo, index) => (
          <div className="hatch-inline-form" key={repo.remote}>
            <code>{repo.remote}</code>
            {index === 0 && <span className="text-muted">primary</span>}
            {declaration(repo.remote)}
            <input
              placeholder="Base branch"
              value={repo.baseBranch ?? ''}
              onChange={(e) =>
                write(list.map((entry, i) => (i === index ? { ...entry, baseBranch: e.target.value || null } : entry)))
              }
            />
            {project.canAdminister ? (
              <label>
                <input
                  type="checkbox"
                  checked={repo.changelog ?? false}
                  onChange={(e) =>
                    write(list.map((entry, i) => (i === index ? { ...entry, changelog: e.target.checked } : entry)))
                  }
                />
                Writes a changelog
              </label>
            ) : (
              repo.changelog && <span className="text-muted">writes a changelog</span>
            )}
            {changelogStatus(repo.remote)}
            <div className="hatch-reorder">
              <Button
                disabled={index === 0}
                aria-label={`Move ${repo.remote} up`}
                title={`Move ${repo.remote} up`}
                onClick={() => write(moved(list, index, index - 1))}
              >
                ↑
              </Button>
              <Button
                disabled={index === list.length - 1}
                aria-label={`Move ${repo.remote} down`}
                title={`Move ${repo.remote} down`}
                onClick={() => write(moved(list, index, index + 1))}
              >
                ↓
              </Button>
            </div>
            <Button variant="danger" onClick={() => write(withoutRemote(list, index))}>
              Remove
            </Button>
          </div>
        ))}
        <div className="hatch-inline-form">
          <input placeholder="Remote" value={remote} onChange={(e) => setRemote(e.target.value)} />
          <input placeholder="Base branch" value={baseBranch} onChange={(e) => setBaseBranch(e.target.value)} />
          <Button disabled={repositoryObjection(remote) !== null} onClick={add}>
            Add
          </Button>
        </div>

        <h2 className="hatch-section-title">Landing</h2>
        {project.canAdminister ? (
          <>
            <fieldset className="hatch-landing-choice">
              <label>
                <input
                  type="radio"
                  name={landingName}
                  checked={draft.landing === 'pull-request'}
                  onChange={() => setDraft((d) => d && { ...d, landing: 'pull-request' })}
                />
                By pull request
              </label>
              <label>
                <input
                  type="radio"
                  name={landingName}
                  checked={draft.landing === 'trunk'}
                  onChange={() => setDraft((d) => d && { ...d, landing: 'trunk' })}
                />
                On the trunk
              </label>
            </fieldset>
            <p className="hatch-section-hint text-muted">
              Trunk landing pushes the session's commits straight to the trunk branch - no branch, no pull request -
              and the loop carries the ticket to Done once the trunk is green.
            </p>
            <label>
              <input
                type="checkbox"
                checked={draft.checksRequired}
                onChange={(e) => setDraft((d) => d && { ...d, checksRequired: e.target.checked })}
              />
              Checks are required
            </label>
            {draft.landing === 'pull-request' && (
              <>
                <label>
                  <input
                    type="checkbox"
                    checked={draft.updateBeforeMerge ?? true}
                    onChange={(e) => setDraft((d) => d && { ...d, updateBeforeMerge: e.target.checked })}
                  />
                  Bring a branch current with the trunk before merging it
                </label>
                <p className="hatch-section-hint text-muted">
                  Off, the merge train merges a pull request whose branch merges cleanly and whose build passes, even
                  when the trunk has moved on since. No second build, so the train moves faster; the trunk's own build
                  catches a break, and it is fixed forward.
                </p>
              </>
            )}
            <label>
              <input
                type="checkbox"
                checked={draft.onePullRequest}
                onChange={(e) => setDraft((d) => d && { ...d, onePullRequest: e.target.checked })}
              />
              A story's tasks share one branch and one pull request
            </label>
            <p className="hatch-section-hint text-muted">
              The default for every story in this project; unless every story follows the project (below), a story
              can override it either way. Off, each task gets its own branch and pull request, merged one after
              another.
            </p>
            <fieldset className="hatch-landing-choice">
              <label>
                <input
                  type="radio"
                  name={policyName}
                  checked={draft.onePullRequestPolicy === 'optional'}
                  onChange={() => setDraft((d) => d && { ...d, onePullRequestPolicy: 'optional' })}
                />
                Stories may set their own, either way
              </label>
              <label>
                <input
                  type="radio"
                  name={policyName}
                  checked={draft.onePullRequestPolicy === 'enforced'}
                  onChange={() => setDraft((d) => d && { ...d, onePullRequestPolicy: 'enforced' })}
                />
                Every story follows the project
              </label>
            </fieldset>
            <p className="hatch-section-hint text-muted">
              Enforcing it means no story or bug may be given a setting of its own; a setting already on a story
              with nothing started under it is returned to the project's default when this is turned on.
            </p>
            {(project.onePullRequestPolicyBy || project.onePullRequestPolicyAt) && (
              <p className="hatch-section-hint text-muted">
                set by {project.onePullRequestPolicyBy} on{' '}
                {project.onePullRequestPolicyAt ? new Date(project.onePullRequestPolicyAt).toLocaleDateString() : ''}
              </p>
            )}
            <label>
              <input
                type="checkbox"
                checked={draft.autoHealBugEnabled}
                onChange={(e) => setDraft((d) => d && { ...d, autoHealBugEnabled: e.target.checked })}
              />
              File a bug when the trunk fails
            </label>
            <p className="hatch-section-hint text-muted">
              Files a bug the moment a repository's trunk build fails, so the loop can start healing it with no
              session. A pre-approved issue already in flight may carry the fix instead, and then no bug is filed.
            </p>
            <fieldset className="hatch-landing-choice" disabled={!draft.autoHealBugEnabled}>
              <div className="hatch-field-pair">
                <Field label="Priority" as="div">
                  <PriorityControl
                    issueKey=""
                    priority={draft.autoHealBugPriority}
                    priorityOwn={draft.autoHealBugPriority}
                    priorityFrom={null}
                    directory={directory}
                    inheritable={false}
                    onChange={(priority) => {
                      // No Inherit step is drawn here: the ticket it files has no parent.
                      if (priority !== 'inherit') setDraft((d) => d && { ...d, autoHealBugPriority: priority });
                    }}
                  />
                </Field>
                <Field label="Pre-approval" as="div">
                  <PreApprovalControl
                    issueKey=""
                    preApproval={draft.autoHealBugPreApproval}
                    preApprovalOwn={draft.autoHealBugPreApproval}
                    preApprovalFrom={null}
                    directory={directory}
                    canApprove={project.canApprove}
                    inheritable={false}
                    onChange={(level) => {
                      // No Inherit step is drawn here: the ticket it files has no parent.
                      if (level !== 'inherit') setDraft((d) => d && { ...d, autoHealBugPreApproval: level });
                    }}
                  />
                </Field>
              </div>
              <div className="hatch-field-pair">
                <Field
                  label="Model"
                  hint="What the filed bug runs on. A trunk failure is hard to diagnose, so this is the biggest model unless you say otherwise."
                >
                  <Choice
                    value={draft.autoHealBugModel}
                    options={PLAYBOOK_MODELS}
                    onChange={(model) => setDraft((d) => d && { ...d, autoHealBugModel: model })}
                  />
                </Field>
                <Field label="Effort" hint="How much thought the filed bug may spend.">
                  <Choice
                    value={draft.autoHealBugEffort}
                    options={PLAYBOOK_EFFORTS}
                    onChange={(effort) => setDraft((d) => d && { ...d, autoHealBugEffort: effort })}
                  />
                </Field>
              </div>
              <Field label="Column">
                <select
                  value={draft.autoHealBugStatusId ?? ''}
                  onChange={(e) =>
                    setDraft((d) => d && { ...d, autoHealBugStatusId: e.target.value === '' ? null : Number(e.target.value) })
                  }
                >
                  <option value="">Automatic (tracks the column that feeds implementation)</option>
                  {(statuses ? boardColumns(statuses).filter((s) => !s.isTerminal) : []).map((s) => (
                    <option key={s.id} value={s.id}>
                      {s.name}
                    </option>
                  ))}
                </select>
              </Field>
            </fieldset>
            <div className="hatch-inline-form">
              <label>
                Reflects every{' '}
                <input
                  inputMode="numeric"
                  value={draft.reflectionCadenceDays}
                  onChange={(e) => setDraft((d) => d && { ...d, reflectionCadenceDays: e.target.value })}
                />{' '}
                day(s)
              </label>
              <Button loading={reflecting} onClick={() => void reflectNow()}>
                Reflect now
              </Button>
            </div>
            {reflectError && <p className="text-danger">{reflectError}</p>}
            {project.reflectionCadenceDays !== null && (
              <p className="hatch-section-hint text-muted">
                Next due {project.reflectionNextDueAt ? new Date(project.reflectionNextDueAt).toLocaleDateString() : ''}. Blank
                turns it off.
              </p>
            )}
            {reflectionWaitsForPerson(draft) && (
              <p className="hatch-section-hint text-muted">
                Each reflection, and each hypothesis it files, will wait in review for a person to close it. Turn on{' '}
                <em>A no-code declaration closes the ticket</em>, below, and they close themselves.
              </p>
            )}
            <ProjectFeedControls
              draft={draft}
              columns={feedColumnChoices(statuses ?? [])}
              suggested={suggestedFeedColumns(statuses ?? [])}
              onChange={(patch) => setDraft((d) => d && { ...d, ...patch })}
            />
            <ProjectFeedStanding sentence={feedStandingSentence(feeds, project.id)} />
            <label>
              <input
                type="checkbox"
                checked={draft.screensPitches ?? true}
                onChange={(e) => setDraft((d) => d && { ...d, screensPitches: e.target.checked })}
              />
              Runners read pitches from outside
            </label>
            <ProjectFeedStanding sentence={screeningStandingSentence(screenings, project.id)} />
            <p className="hatch-section-hint text-muted">
              A runner gives each pitch a yes or a no with a reason. A person still decides.
            </p>
            {screeningWaitsForPerson(draft) && (
              <p className="hatch-section-hint text-muted">
                Each screening will wait in review for a person to close it. Turn on{' '}
                <em>A no-code declaration closes the ticket</em>, below, and it closes itself.
              </p>
            )}
            <label>
              Pitches an agent may start a day{' '}
              <input
                type="number"
                inputMode="numeric"
                min={0}
                max={100}
                placeholder={String(project.agentAllowancePerDay ?? 0)}
                value={draft.agentAllowancePerDay ?? ''}
                onChange={(e) => setDraft((d) => d && { ...d, agentAllowancePerDay: e.target.value })}
              />
            </label>
            {agentAllowanceError && <p className="text-danger">{agentAllowanceError}</p>}
            <p className="hatch-section-hint text-muted">
              0 means agents only advise. It acts only in a project with a ladder. A start is on the owner's authority.
            </p>
            {project.agentAllowanceHoldsNothing && <p className="hatch-section-hint text-muted">{AGENT_ALLOWANCE_HOLDS_NOTHING}</p>}
            <label>
              Shaping tickets filed a day{' '}
              <input
                type="number"
                inputMode="numeric"
                min={1}
                max={100}
                value={draft.shapingDailyLimit ?? ''}
                onChange={(e) => setDraft((d) => d && { ...d, shapingDailyLimit: e.target.value })}
              />
            </label>
            <p className="hatch-section-hint text-muted">
              Nothing is filed until a person asks for a project's next levels on the Readiness page.
            </p>
            <label>
              <input
                type="checkbox"
                checked={draft.repoSourced}
                disabled={list.length === 0}
                onChange={(e) => setDraft((d) => d && { ...d, repoSourced: e.target.checked })}
              />
              Read playbooks from <code>.hatch/playbooks.yaml</code> on the trunk
            </label>
            {list.length === 0 && (
              <p className="hatch-section-hint text-muted">
                {project.key} binds no repository - bind one on the Projects page first.
              </p>
            )}
            {(project.repoSourcedBy || project.repoSourcedAt) && (
              <p className="hatch-section-hint text-muted">
                set by {project.repoSourcedBy} on {project.repoSourcedAt ? new Date(project.repoSourcedAt).toLocaleDateString() : ''}
              </p>
            )}
            <label>
              <input
                type="checkbox"
                checked={draft.checkApprovesMerge}
                onChange={(e) => setDraft((d) => d && { ...d, checkApprovesMerge: e.target.checked })}
              />
              A passing check approves the merge
            </label>
            <p className="hatch-section-hint text-muted">
              A check playbook's pass out of the review column lands the ticket in the protected Merges PR column, and
              the runner merges it from there. Off, a person drags it there.
            </p>
            {statuses && !hasMergeColumn(statuses) && (
              <p className="hatch-section-hint text-muted">
                No column on the board is both Protected and Merges PR, so this does nothing until one is.
              </p>
            )}
            {(project.checkApprovesMergeBy || project.checkApprovesMergeAt) && (
              <p className="hatch-section-hint text-muted">
                set by {project.checkApprovesMergeBy} on{' '}
                {project.checkApprovesMergeAt ? new Date(project.checkApprovesMergeAt).toLocaleDateString() : ''}
              </p>
            )}
            <label>
              <input
                type="checkbox"
                checked={draft.noCodeCloses}
                onChange={(e) => setDraft((d) => d && { ...d, noCodeCloses: e.target.checked })}
              />
              A no-code declaration closes the ticket
            </label>
            <p className="hatch-section-hint text-muted">
              A ticket that declared it finished with no code is carried from review to Done on the next pass, with no
              person and no session. Off, only a pre-approved one is; the rest wait for a person.
            </p>
            {(project.noCodeClosesBy || project.noCodeClosesAt) && (
              <p className="hatch-section-hint text-muted">
                set by {project.noCodeClosesBy} on{' '}
                {project.noCodeClosesAt ? new Date(project.noCodeClosesAt).toLocaleDateString() : ''}
              </p>
            )}
            <label>
              <input
                type="checkbox"
                checked={draft.runnersWorkContributions}
                onChange={(e) => setDraft((d) => d && { ...d, runnersWorkContributions: e.target.checked })}
              />
              Runners work contributions
            </label>
            <p className="hatch-section-hint text-muted">
              Lets runners resolve conflicts and fix failing builds on a contribution's branch. Off, a contribution in
              review waits for a person.
            </p>
            {(project.runnersWorkContributionsBy || project.runnersWorkContributionsAt) && (
              <p className="hatch-section-hint text-muted">
                set by {project.runnersWorkContributionsBy} on{' '}
                {project.runnersWorkContributionsAt
                  ? new Date(project.runnersWorkContributionsAt).toLocaleDateString()
                  : ''}
              </p>
            )}
            <label>
              <input
                type="checkbox"
                checked={draft.filesContributions}
                onChange={(e) => setDraft((d) => d && { ...d, filesContributions: e.target.checked })}
              />
              Files contributions
            </label>
            <p className="hatch-section-hint text-muted">
              Files this project's outside pull requests as contributions on the board. Off, they are left alone.
            </p>
            {(project.filesContributionsBy || project.filesContributionsAt) && (
              <p className="hatch-section-hint text-muted">
                set by {project.filesContributionsBy} on{' '}
                {project.filesContributionsAt ? new Date(project.filesContributionsAt).toLocaleDateString() : ''}
              </p>
            )}
            <label>
              <input
                type="checkbox"
                checked={draft.allowsUnsignedCommits}
                onChange={(e) => setDraft((d) => d && { ...d, allowsUnsignedCommits: e.target.checked })}
              />
              Allow unsigned commits
            </label>
            <p className="hatch-section-hint text-muted">
              Off, only runners that sign their commits will work this project.
            </p>
            {(project.allowsUnsignedCommitsBy || project.allowsUnsignedCommitsAt) && (
              <p className="hatch-section-hint text-muted">
                set by {project.allowsUnsignedCommitsBy} on{' '}
                {project.allowsUnsignedCommitsAt ? new Date(project.allowsUnsignedCommitsAt).toLocaleDateString() : ''}
              </p>
            )}
            <label>
              <input
                type="checkbox"
                checked={draft.keysPickModels}
                onChange={(e) => setDraft((d) => d && { ...d, keysPickModels: e.target.checked })}
              />
              Keys may set or lower picks
            </label>
            <p className="hatch-section-hint text-muted">
              A session's key may set a pick where there is none, or lower one. It can never raise or clear one.
            </p>
            {(project.keysPickModelsBy || project.keysPickModelsAt) && (
              <p className="hatch-section-hint text-muted">
                set by {project.keysPickModelsBy} on{' '}
                {project.keysPickModelsAt ? new Date(project.keysPickModelsAt).toLocaleDateString() : ''}
              </p>
            )}
            <label>
              Decisions limit{' '}
              <input
                inputMode="numeric"
                value={draft.decisionsLimit ?? ''}
                onChange={(e) => setDraft((d) => d && { ...d, decisionsLimit: e.target.value })}
              />
            </label>
            <p className="hatch-section-hint text-muted">
              How many decisions this project may owe a person at once. Blank means no limit.
            </p>
            {(project.decisionsLimitBy || project.decisionsLimitAt) && (
              <p className="hatch-section-hint text-muted">
                set by {project.decisionsLimitBy} on{' '}
                {project.decisionsLimitAt ? new Date(project.decisionsLimitAt).toLocaleDateString() : ''}
              </p>
            )}
            <label>
              <input
                type="checkbox"
                checked={draft.bindsTracker}
                disabled={list.length === 0}
                onChange={(e) => setDraft((d) => d && { ...d, bindsTracker: e.target.checked })}
              />
              This project binds the tracker's own repository
            </label>
            <p className="hatch-section-hint text-muted">
              Only one project does: setting this takes it from whichever project has it now.
            </p>
            {(project.bindsTrackerBy || project.bindsTrackerAt) && (
              <p className="hatch-section-hint text-muted">
                set by {project.bindsTrackerBy} on {project.bindsTrackerAt ? new Date(project.bindsTrackerAt).toLocaleDateString() : ''}
              </p>
            )}
            <RunnerTagsField
              label="Runner tags"
              hint="One tag per line. Only a runner advertising every one of these is handed this project's work. Blank means any runner."
              value={draft.runnerTags}
              onChange={(next) => setDraft((d) => d && { ...d, runnerTags: next })}
            />
          </>
        ) : (
          <>
            <p>{`${draft.landing === 'trunk' ? 'On the trunk' : 'By pull request'}, checks ${draft.checksRequired ? 'required' : 'not required'}${
              draft.landing === 'pull-request'
                ? (draft.updateBeforeMerge ?? true)
                  ? ', branches brought current before merging'
                  : ', branches merged without being brought current'
                : ''
            }, ${draft.onePullRequest ? 'one pull request per story' : 'one pull request per task'}${
              draft.onePullRequestPolicy === 'enforced' ? ', which every story follows' : ', which a story may override'
            }, auto-heal ${
              draft.autoHealBugEnabled
                ? `files a ${draft.autoHealBugPriority} bug at ${draft.autoHealBugPreApproval} pre-approval in ${statuses?.find((s) => s.id === draft.autoHealBugStatusId)?.name ?? 'the automatic column'}, running ${draft.autoHealBugModel} at ${draft.autoHealBugEffort} effort`
                : 'off'
            }, playbooks ${draft.repoSourced ? 'sourced from the repository' : 'written on the board'}, ${
              project.reflectionCadenceDays === null
                ? 'never reflects'
                : `reflects every ${project.reflectionCadenceDays} day(s), next due ${project.reflectionNextDueAt ? new Date(project.reflectionNextDueAt).toLocaleDateString() : 'unknown'}`
            }.`}</p>
            <p>{runnerTagsSentence(project.runnerTags ?? [])}</p>
            <p>{feedSentence(project)}</p>
            <ProjectFeedStanding sentence={feedStandingSentence(feeds, project.id)} />
            <p>{(project.screensPitches ?? true) ? 'Runners read pitches from outside.' : 'Runners do not read pitches from outside.'}</p>
            <ProjectFeedStanding sentence={screeningStandingSentence(screenings, project.id)} />
            <p>{agentAllowanceSentence(project)}</p>
            <p>{shapingSentence(project)}</p>
            <p>
              {project.checkApprovesMerge ? 'A passing check approves the merge' : 'A passing check does not approve the merge'}
              {project.checkApprovesMergeBy || project.checkApprovesMergeAt
                ? `, set by ${project.checkApprovesMergeBy ?? 'unknown'} on ${project.checkApprovesMergeAt ? new Date(project.checkApprovesMergeAt).toLocaleDateString() : 'an unknown date'}`
                : ''}
              .
            </p>
            {(project.onePullRequestPolicyBy || project.onePullRequestPolicyAt) && (
              <p>
                {`The one-pull-request policy was set by ${project.onePullRequestPolicyBy ?? 'unknown'} on ${
                  project.onePullRequestPolicyAt ? new Date(project.onePullRequestPolicyAt).toLocaleDateString() : 'an unknown date'
                }.`}
              </p>
            )}
            <p>
              {project.noCodeCloses ? 'A no-code declaration closes the ticket' : 'A no-code declaration does not close the ticket'}
              {project.noCodeClosesBy || project.noCodeClosesAt
                ? `, set by ${project.noCodeClosesBy ?? 'unknown'} on ${project.noCodeClosesAt ? new Date(project.noCodeClosesAt).toLocaleDateString() : 'an unknown date'}`
                : ''}
              .
            </p>
            <p>
              {project.runnersWorkContributions ? 'Runners work contributions' : 'Runners do not work contributions'}
              {project.runnersWorkContributionsBy || project.runnersWorkContributionsAt
                ? `, set by ${project.runnersWorkContributionsBy ?? 'unknown'} on ${project.runnersWorkContributionsAt ? new Date(project.runnersWorkContributionsAt).toLocaleDateString() : 'an unknown date'}`
                : ''}
              .
            </p>
            <p>
              {project.filesContributions ? 'Files contributions' : 'Does not file contributions'}
              {project.filesContributionsBy || project.filesContributionsAt
                ? `, set by ${project.filesContributionsBy ?? 'unknown'} on ${project.filesContributionsAt ? new Date(project.filesContributionsAt).toLocaleDateString() : 'an unknown date'}`
                : ''}
              .
            </p>
            {!project.allowsUnsignedCommits && (
              <p>
                Allows only signed commits
                {project.allowsUnsignedCommitsBy || project.allowsUnsignedCommitsAt
                  ? `, set by ${project.allowsUnsignedCommitsBy ?? 'unknown'} on ${project.allowsUnsignedCommitsAt ? new Date(project.allowsUnsignedCommitsAt).toLocaleDateString() : 'an unknown date'}`
                  : ''}
                .
              </p>
            )}
            <p>
              {project.keysPickModels ? 'Keys may set or lower picks' : 'Keys may not set picks'}
              {project.keysPickModelsBy || project.keysPickModelsAt
                ? `, set by ${project.keysPickModelsBy ?? 'unknown'} on ${project.keysPickModelsAt ? new Date(project.keysPickModelsAt).toLocaleDateString() : 'an unknown date'}`
                : ''}
              .
            </p>
            <p>
              {project.decisionsLimit == null ? 'No decisions limit' : `Decisions limit of ${project.decisionsLimit}`}
              {project.decisionsLimit != null && (project.decisionsLimitBy || project.decisionsLimitAt)
                ? `, set by ${project.decisionsLimitBy ?? 'unknown'} on ${project.decisionsLimitAt ? new Date(project.decisionsLimitAt).toLocaleDateString() : 'an unknown date'}`
                : ''}
              .
            </p>
            {project.bindsTracker && (
              <p>
                Binds the tracker's own repository
                {project.bindsTrackerBy || project.bindsTrackerAt
                  ? `, set by ${project.bindsTrackerBy ?? 'unknown'} on ${project.bindsTrackerAt ? new Date(project.bindsTrackerAt).toLocaleDateString() : 'an unknown date'}`
                  : ''}
                .
              </p>
            )}
          </>
        )}

        <div className="hatch-question-waits">
          <h2 className="hatch-section-title">Question waits</h2>
          {project.canAdminister && draft.questionWaits ? (
            <>
              {(
                [
                  ['easy', 'Easy to undo', 'Empty is never.'],
                  ['hard', 'Hard to undo', 'Empty is never.'],
                ] as const
              ).map(([kind, label, hint]) => {
                const wait: Wait = draft.questionWaits![kind];
                return (
                  <Field key={kind} as="div" label={label} hint={hint}>
                    <div className="hatch-question-waits__wait">
                      <input
                        inputMode="decimal"
                        aria-label={`${label}: how long`}
                        placeholder={
                          project.questionClockEasyMinutes == null && project.questionClockHardMinutes == null ? '1' : 'never'
                        }
                        value={wait.amount}
                        onChange={(e) => writeWaits({ [kind]: { ...wait, amount: e.target.value } })}
                      />
                      <select
                        aria-label={`${label}: unit`}
                        value={wait.unit}
                        onChange={(e) => writeWaits({ [kind]: { ...wait, unit: e.target.value as WaitUnit } })}
                      >
                        {(['minutes', 'hours', 'days'] as const).map((unit) => (
                          <option key={unit} value={unit}>
                            {wait.amount.trim() === '1' ? unit.slice(0, -1) : unit}
                          </option>
                        ))}
                      </select>
                    </div>
                  </Field>
                );
              })}
              <h3 className="hatch-question-waits__away-title">While every owner is away</h3>
              {(
                [
                  ['awayEasy', 'Easy to undo, away'],
                  ['awayHard', 'Hard to undo, away'],
                ] as const
              ).map(([kind, label]) => {
                const wait: Wait = draft.questionWaits![kind];
                return (
                  <Field key={kind} as="div" label={label} hint="Empty is the usual wait.">
                    <div className="hatch-question-waits__wait">
                      <input
                        inputMode="decimal"
                        aria-label={`${label}: how long`}
                        placeholder="usual"
                        value={wait.amount}
                        onChange={(e) => writeWaits({ [kind]: { ...wait, amount: e.target.value } })}
                      />
                      <select
                        aria-label={`${label}: unit`}
                        value={wait.unit}
                        onChange={(e) => writeWaits({ [kind]: { ...wait, unit: e.target.value as WaitUnit } })}
                      >
                        {(['minutes', 'hours', 'days'] as const).map((unit) => (
                          <option key={unit} value={unit}>
                            {wait.amount.trim() === '1' ? unit.slice(0, -1) : unit}
                          </option>
                        ))}
                      </select>
                    </div>
                  </Field>
                );
              })}
              <fieldset className="hatch-question-waits__level" aria-label="What happens when a wait ends">
                <label>
                  <input
                    type="radio"
                    name={clockLevelName}
                    checked={draft.questionWaits.level === 'build'}
                    onChange={() => writeWaits({ level: 'build' as QuestionLevel })}
                  />
                  Built, and the merge waits
                </label>
                <label>
                  <input
                    type="radio"
                    name={clockLevelName}
                    checked={draft.questionWaits.level === 'merge'}
                    onChange={() => writeWaits({ level: 'merge' as QuestionLevel })}
                  />
                  Built and merged
                </label>
              </fieldset>
              {clockError && <p className="text-danger">{clockError}</p>}
              <p className="hatch-section-hint text-muted">
                A question nobody answers goes ahead on its recommendation after this long, unless the recommendation needs a
                person. You look it over afterwards.
              </p>
              {(project.questionClockBy || project.questionClockAt) && (
                <p className="hatch-section-hint text-muted">
                  set by {project.questionClockBy} on{' '}
                  {project.questionClockAt ? new Date(project.questionClockAt).toLocaleDateString() : ''}
                </p>
              )}
            </>
          ) : (
            <>
              <p>
                {questionWaitsSentence(
                  project.questionClockEasyMinutes,
                  project.questionClockHardMinutes,
                  project.questionClockLevel,
                  project.questionClockAwayEasyMinutes,
                  project.questionClockAwayHardMinutes,
                )}
              </p>
              {(project.questionClockEasyMinutes != null ||
                project.questionClockHardMinutes != null ||
                project.questionClockAwayEasyMinutes != null ||
                project.questionClockAwayHardMinutes != null) &&
                (project.questionClockBy || project.questionClockAt) && (
                  <p className="hatch-section-hint text-muted">
                    set by {project.questionClockBy ?? 'unknown'} on{' '}
                    {project.questionClockAt ? new Date(project.questionClockAt).toLocaleDateString() : 'an unknown date'}
                  </p>
                )}
            </>
          )}
        </div>

        <h2 className="hatch-section-title">Board</h2>
        {project.canAdminister ? (
          <>
            <label>
              <input
                type="checkbox"
                checked={draft.storiesOnEpics}
                onChange={(e) => setDraft((d) => d && { ...d, storiesOnEpics: e.target.checked })}
              />
              Show stories on epics, not the board
            </label>
            <p className="hatch-section-hint text-muted">
              Stories are drawn inside their epic's card instead of as cards of their own; off, the board is exactly as it is today.
            </p>
          </>
        ) : (
          <p>Stories {project.storiesOnEpics ? 'shown on their epics' : 'shown on the board'}.</p>
        )}

        {(project.canAdminister || project.priority !== 'normal') && (
          <>
            <h2 className="hatch-section-title">Level</h2>
            {project.canAdminister ? (
              <>
                <div className="hatch-dialog-level">
                  <LevelButton
                    current={level}
                    name={`${project.key} — ${project.name}`}
                    glyph="expedite"
                    onPress={() => setLevel(levelAfterPress(level, 'expedite'))}
                  />
                  <LevelButton
                    current={level}
                    name={`${project.key} — ${project.name}`}
                    glyph="deprioritize"
                    onPress={() => setLevel(levelAfterPress(level, 'deprioritize'))}
                  />
                  <LevelButton
                    current={level}
                    name={`${project.key} — ${project.name}`}
                    glyph="pause"
                    onPress={() => setLevel(levelAfterPress(level, 'pause'))}
                  />
                </div>
                <p className="hatch-section-hint text-muted">
                  An expedited project's tickets are worked first; a low one's are worked when no other project has work; a paused one's are not worked at all.
                </p>
              </>
            ) : (
              <p>{{ expedited: 'Expedited.', low: 'Low priority.', normal: '', paused: 'Paused.' }[project.priority]}</p>
            )}
          </>
        )}

        {project.kind !== 'list' && (
          <>
            <h2 className="hatch-section-title">Climbs</h2>
            <ProjectClimbsControls
              value={draft.areasClimbingAtOnce ?? ''}
              saved={project.areasClimbingAtOnce ?? DEFAULT_AREAS_CLIMBING_AT_ONCE}
              canEdit={project.canAdminister}
              noLadder={ladderRead !== null && ladderRead.projectId === ladderProjectId && !hasLadder(ladderRead.ladder)}
              error={climbsError}
              onChange={(value) => setDraft((d) => d && { ...d, areasClimbingAtOnce: value })}
            />
          </>
        )}

        {project.kind !== 'list' && (
          <>
            <h2 className="hatch-section-title">Ladder</h2>
            <p className="hatch-section-hint text-muted">
              What each of the nine readiness levels means for this project is read and edited on its own screen.{' '}
              <Link className="hatch-ladder-link" to={`/projects/${project.id}/ladder`}>
                Open the ladder
              </Link>
            </p>
          </>
        )}

        <h2 className="hatch-section-title">Members</h2>
        {!hasOwner(project.members) && (
          <Button loading={claiming} onClick={() => void claim()}>
            Claim
          </Button>
        )}
        {members.length === 0 && <p className="text-muted">No members.</p>}
        {members.map((member) => {
          const otherRole = member.role === 'owner' ? 'approver' : 'owner';
          const roleObj = roleObjection(members, member.personId, otherRole);
          const removeObj = removeObjection(members, member.personId);
          const preApproveObj = preApprovalObjection(member);
          const saved = project.members.find((m) => m.personId === member.personId);
          const savedAccount = (saved?.forgeLogin ?? '').trim();
          const memberAway = memberAwayText(saved?.awayUntil);
          return (
            <div key={member.personId}>
              <div className="hatch-inline-form">
                <span>{member.name}</span>
                {memberAway && <span className="text-muted">{memberAway}</span>}
                {project.canAdminister ? (
                  <>
                    <select
                      aria-label={`Role of ${member.name}`}
                      value={member.role}
                      disabled={roleObj !== null}
                      title={roleObj ?? undefined}
                      onChange={(e) => writeMembers(reroled(members, member.personId, e.target.value))}
                    >
                      <option value="owner">owner</option>
                      <option value="approver">approver</option>
                    </select>
                    <Button
                      variant="danger"
                      disabled={removeObj !== null}
                      title={removeObj ?? undefined}
                      onClick={() => writeMembers(withoutMember(members, member.personId))}
                    >
                      Remove
                    </Button>
                  </>
                ) : (
                  <span>{member.role}</span>
                )}
              </div>
              {project.canAdminister ? (
                <div className="hatch-member-account">
                  <label>
                    The account {member.name} opens pull requests from
                    <input
                      type="text"
                      aria-label={`Forge account of ${member.name}`}
                      value={member.forgeLogin ?? ''}
                      maxLength={100}
                      autoComplete="off"
                      onChange={(e) => writeMembers(withForgeLogin(members, member.personId, e.target.value))}
                    />
                  </label>
                  <label>
                    <input
                      type="checkbox"
                      checked={member.preApprovesPullRequests ?? false}
                      disabled={preApproveObj !== null}
                      title={preApproveObj ?? undefined}
                      onChange={(e) => writeMembers(withPreApproval(members, member.personId, e.target.checked))}
                    />
                    Pre-approve their outside pull requests
                  </label>
                  {(saved?.preApprovesPullRequestsBy || saved?.preApprovesPullRequestsAt) && (
                    <p className="hatch-section-hint text-muted">
                      set by {saved.preApprovesPullRequestsBy} on{' '}
                      {saved.preApprovesPullRequestsAt
                        ? new Date(saved.preApprovesPullRequestsAt).toLocaleDateString()
                        : ''}
                    </p>
                  )}
                  {!draft.filesContributions && (
                    <p className="hatch-section-hint text-muted">
                      This does nothing until the project files outside pull requests.
                    </p>
                  )}
                </div>
              ) : (
                savedAccount !== '' && (
                  <p className="hatch-section-hint text-muted">
                    Opens pull requests as {savedAccount}
                    {saved?.preApprovesPullRequests ? ', pre-approved' : ''}
                  </p>
                )
              )}
            </div>
          );
        })}
        {project.canAdminister && (
          <div className="hatch-inline-form">
            <select aria-label="Add member" value={personPick} onChange={(e) => setPersonPick(e.target.value)}>
              <option value="">Pick a person</option>
              {availablePeople.map((person) => (
                <option key={person.id} value={person.id}>
                  {person.name}
                </option>
              ))}
            </select>
            <Button disabled={!personPick} onClick={addMember}>
              Add
            </Button>
          </div>
        )}
      </div>
    </Modal>
  );
}
