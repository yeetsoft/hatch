import { useEffect, useRef, useState } from 'react';
import { Button, EmptyState, Field, Modal, Text, markVars } from '@hatch/ui';
import { modalAnswersKey } from '@hatch/ui/modalFocus';
import { createIssue } from '../api/client';
import { useHoldsUnsavedText } from '../lib/unsavedText';
import { removeAttachmentLinks } from '../lib/attachmentList';
import { resolveDefaultProject, readRememberedProject, writeRememberedProject } from '../lib/defaultProject';
import { appendBlock } from '../lib/descriptionImage';
import { appHref } from '../lib/basename';
import { message } from '../lib/errors';
import { scopedPath } from '../lib/scope';
import { fileChord } from '../lib/shortcuts';
import { PROBABLE_KEY_HINT, newIssueTitle, probableKey } from '../lib/newIssueHeader';
import { HUMAN_WORK_VALUES } from '../lib/humanWork';
import { onePrToFile } from '../lib/onePr';
import { startBlocked, startColumns, startInForce, statusIdToFile } from '../lib/startColumn';
import { parentCandidates, parentEmptyMessage, parentHint, parentInForce, parentLookupFilter } from '../lib/parents';
import type { PickedRow } from '../lib/pickerLookup';
import { useIssueConfirmations } from '../lib/useIssueConfirmations';
import { useCoarsePointer } from '../lib/viewport';
import { AttachmentDropZone } from './AttachmentDropZone';
import { AttachmentList } from './AttachmentList';
import { DesignBand } from './DesignControl';
import { HumanWorkBand } from './HumanWorkControl';
import { IssuePicker } from './IssuePicker';
import { MarkdownEditor, type MarkdownEditorHandle } from './MarkdownEditor';
import { DatesSection } from './DatesSection';
import { MomentField } from './MomentField';
import { OnePrSteps, type OnePrSetting } from './OnePrControl';
import { PreApprovalControl, type PreApprovalOwn } from './PreApprovalControl';
import { PriorityControl, type PriorityOwn } from './PriorityControl';
import { ProjectChooser } from './ProjectChooser';
import { StatusSteps } from './StatusSteps';
import { CategoryControl } from './CategoryControl';
import { TitleLevelControl } from './TitleLevelControl';
import { categoryAtFiling } from '../lib/category';
import { TypeControl } from './TypeControl';
import { LEGAL_PARENT_TYPES } from '../types';
import type { AssigneeDirectory, HumanWork, Issue, IssueCard, IssueType, Project, Status, TitleLevel, Category } from '../types';

/** The three ways to file: stay where you are (**File it**), go to the new
    issue in this tab (**File and open**), or open it in a second tab and stay
    (**File and open in new tab**). */
export type FilePress = 'file' | 'open' | 'tab';

/** What a filing sends for a level the dialog carries with a default: the
    level itself when it was touched, nothing when it was left at the
    default - the server refuses the field's raw presence from a key, even
    the default, so an untouched dialog must send exactly what it always
    has. For priority the default is Inherit, so Normal is a choice and is
    sent. */
export function omitDefault<T extends string, D extends string>(level: T, defaultLevel: D): Exclude<T, D> | undefined {
  return (level as string) === defaultLevel ? undefined : (level as Exclude<T, D>);
}

/** The one-PR Field for a story or a bug: the steps, or, under a project that
    enforces its own default, one muted line saying so in place of them - and
    nothing at all for any other type. Exported so a test can render it on a
    story or a bug directly, the dialog's own `type` being state no render of
    it from the outside can reach (see `omitDefault` above). */
export function OnePrField({
  type,
  projectKey,
  enforced,
  value,
  busy,
  onChange,
}: {
  type: IssueType;
  projectKey: string | null | undefined;
  enforced: boolean;
  value: OnePrSetting;
  busy: boolean;
  onChange: (value: OnePrSetting) => void;
}) {
  if (type !== 'story' && type !== 'bug') return null;

  return (
    <Field
      label="One pull request"
      as="div"
      hint={`Whether this ${type}'s tasks share its branch and open one pull request, merged once, instead of one each.`}
    >
      {enforced ? (
        <Text tone="muted">{projectKey} enforces its one-PR default on every story</Text>
      ) : (
        <OnePrSteps
          value={value}
          label={`Set the new ${type}'s one pull request setting`}
          busy={busy}
          onChange={onChange}
        />
      )}
    </Field>
  );
}

/** The "Who works it" Field: one step per value for a person, and for a key
    holder the word alone - the server refuses a key's `humanWork`, so a press
    could only be refused. Exported so a test can render it without driving the
    dialog. */
export function WhoWorksItField({
  value,
  directory,
  onChange,
}: {
  value: HumanWork;
  directory: AssigneeDirectory | null;
  onChange: (value: HumanWork) => void;
}) {
  const chosen = HUMAN_WORK_VALUES.find((step) => step.name === value) ?? HUMAN_WORK_VALUES[0];

  return (
    <Field
      label="Who works it"
      as="div"
      hint="Local: somebody is working it outside the runners, and no runner picks it up. Inherit takes the nearest ancestor's setting."
    >
      {directory?.me?.kind === 'person' ? (
        <HumanWorkBand current={value} landing={undefined} onPick={onChange} />
      ) : (
        <span className={`hatch-humanwork-said${chosen.class ? ` ${chosen.class}` : ''}`}>{chosen.word}</span>
      )}
    </Field>
  );
}

/** The "Design" Field: `No` and `Yes` for a person, and for a key holder the
    word alone - the server refuses a key's `design` even as `false`, so a
    press could only be refused. Exported so a test can render it without
    driving the dialog. */
export function DesignField({
  value,
  directory,
  onChange,
}: {
  value: boolean;
  directory: AssigneeDirectory | null;
  onChange: (value: boolean) => void;
}) {
  return (
    <Field
      label="Design"
      as="div"
      hint="Whether a design session runs before this is broken down."
    >
      {directory?.me?.kind === 'person' ? (
        <DesignBand design={value} landing={false} onPick={onChange} />
      ) : (
        <span className={`hatch-design-said${value ? ' on' : ''}`}>{value ? 'Design' : 'No design'}</span>
      )}
    </Field>
  );
}

/**
 * Filing an issue: a band under the title bar naming the project, then the type, a title, the
 * two levels (priority and pre-approval, on one row), somewhere to start writing, the parent it
 * hangs under, the column it starts in, who works it, whether it is marked for design, the one-PR setting for a story or a
 * bug, and last the two dates, folded until wanted.
 * No position - the server puts a new issue at the bottom of its column. The column is
 * the leftmost unless the person chooses another, and a choice is sent only then.
 */
export function NewIssueDialog({
  open,
  projects,
  candidates,
  statuses,
  defaultProjectKey,
  directory,
  onClose,
  onCreated,
  scopeKeys,
}: {
  open: boolean;
  projects: Project[];
  /** Every column, in board order. The dialog offers the ones an issue may be
      born in - see lib/startColumn.ts. */
  statuses: Status[];
  /** The board's cards. The dialog filters them down to what the chosen
      project and type may hang under - see lib/parents.ts. */
  candidates: IssueCard[];
  /** The board's current project filter, `''` when unfiltered - tried before
      the remembered project. */
  defaultProjectKey: string;
  /** Everybody who could own an issue, and who the caller is - handed
      straight to `PriorityControl` and `PreApprovalControl`, the same as
      the issue page and the peek already do. */
  directory: AssigneeDirectory | null;
  onClose: () => void;
  /** Called with the filed issue once it is filed, and which press filed it:
      **File it**, **File and open**, or **File and open in new tab**. The new
      tab is opened by the dialog itself, in the press, so the caller has
      nothing to do for `'tab'`. Not awaited: the dialog closes at once. */
  onCreated: (created: Issue, press: FilePress) => void | Promise<void>;
  /** The scope the new tab keeps - the same keys the callers hand `scopedPath`. */
  scopeKeys: string[];
}) {
  const [projectId, setProjectId] = useState<number | null>(null);
  const [type, setType] = useState<IssueType>('story');
  const [onePr, setOnePr] = useState<OnePrSetting>('inherit');
  const [priority, setPriority] = useState<PriorityOwn>('inherit');
  const [preApproval, setPreApproval] = useState<PreApprovalOwn>('inherit');
  const [titleLevel, setTitleLevel] = useState<TitleLevel>('tidy');
  // Null until the pill is pressed: the server's own rule files it then.
  const [category, setCategory] = useState<Category | null>(null);
  const [humanWork, setHumanWork] = useState<HumanWork>('inherit');
  const [design, setDesign] = useState(false);
  const [parentPick, setParentPick] = useState<PickedRow | null>(null);
  const [startPick, setStartPick] = useState<number | null>(null);
  const [title, setTitle] = useState('');
  const [description, setDescription] = useState('');
  const [readyAt, setReadyAt] = useState('');
  const [dueAt, setDueAt] = useState('');
  // Folded whenever the dialog opens: see DatesSection.
  const [datesOpen, setDatesOpen] = useState(false);
  const [error, setError] = useState<string | null>(null);
  // Which press is in flight: only that button spins, the other waits.
  const [mode, setMode] = useState<FilePress | null>(null);
  const saving = mode !== null;
  // A chord can reach `submit` twice (the editor's own hook and the document
  // listener below), and a second filing of the same fields must not go out.
  const inFlight = useRef(false);
  const panelRef = useRef<HTMLDivElement>(null);
  const { confirm } = useIssueConfirmations();
  // A touch screen opens the dialog with no field focused, so no keyboard rises over it.
  const coarse = useCoarsePointer();
  const editorRef = useRef<MarkdownEditorHandle>(null);

  const chosen = projectId ?? resolveDefaultProject(projects, defaultProjectKey, readRememberedProject());

  // The pick is kept as chosen and clamped on the way out, as ChildComposer
  // does its type: a project or type the pick is no candidate for reads
  // `— none —` and files none, and switching back shows it again - now via
  // parentInForce, over a pick that may be a lookup's row rather than a card
  // in `parents`. No effect.
  const projectKey = projects.find((p) => p.id === chosen)?.key;
  const parents = projectKey ? parentCandidates(candidates, projectKey, type) : [];
  const picked = parentInForce(parentPick, projectKey, type);
  const parent = picked?.key ?? null;
  // What the ticket will be filed with, said until the pill is pressed - the
  // server's rule: Bug for a bug, else the parent's, else None.
  const parentsCategory = parent ? candidates.find((c) => c.key === parent)?.category ?? 'none' : null;
  const shownCategory = categoryAtFiling(category, type, parentsCategory);
  const project = projects.find((p) => p.id === chosen);
  const keyPreview = probableKey(project);
  const canApprove = project?.canApprove ?? false;
  const enforced = project?.onePullRequestPolicy === 'enforced';
  // Clamped on the way out like `parent` is: a stored preapproved that the
  // chosen project's approver may not set would otherwise be refused by the
  // server once File it is pressed, rather than kept locked here as it was
  // while the band was open.
  const clampedPreApproval: PreApprovalOwn = !canApprove && preApproval === 'preapproved' ? 'inherit' : preApproval;
  // The starting column is kept as picked and clamped the same way: a pick the
  // chosen project's caller may not make falls back to the leftmost, and
  // switching back shows it again.
  const starts = startColumns(statuses);
  const startId = startInForce(starts, startPick, project);

  // The dialog's state survives a Cancel, so these are put back by hand as it closes, however it was
  // closed: the project picked is dropped, and the dates fold. A cancelled draft keeps its dates and
  // reopens folded, the heading naming them. Adjusted in render, not in the close handler, since a row
  // of dialogs closes one on the scrim's click without going through it.
  useHoldsUnsavedText(open && description.trim() !== '');
  const [wasOpen, setWasOpen] = useState(open);
  if (wasOpen !== open) {
    setWasOpen(open);
    if (!open) {
      setProjectId(null);
      setDatesOpen(false);
    }
  }

  async function submit(press: FilePress) {
    if (inFlight.current) return;
    if (chosen === null) {
      setError('there are no projects yet - make one on the Projects page');
      return;
    }

    inFlight.current = true;
    setMode(press);
    // The tab is opened here, inside the press: the issue's key is known only
    // once the server answers, and a tab opened then is no longer the press's
    // own, so a browser blocks it. It is sent to the issue's page below, and
    // closed if the filing is refused. A browser that gives no tab leaves
    // `null`: the issue is still filed, as with File it.
    let tab: Window | null = null;
    if (press === 'tab') {
      tab = window.open('about:blank', '_blank');
      if (tab) tab.opener = null;
    }
    try {
      const created = await createIssue({
        projectId: chosen,
        type,
        parentKey: parent,
        title,
        description,
        readyAt,
        dueAt,
        onePr: onePrToFile(type, onePr, enforced),
        priority: omitDefault(priority, 'inherit'),
        preApproval: omitDefault(clampedPreApproval, 'inherit'),
        titleLevel: omitDefault(titleLevel, 'tidy'),
        category: category ?? undefined,
        humanWork: omitDefault(humanWork, 'inherit'),
        design: design || undefined,
        statusId: statusIdToFile(starts, startId),
      });
      // Only here, on the way out of the success path: a filing the server
      // refused goes to the catch below and raises nothing, and the dialog goes
      // on showing the refusal as it always has.
      confirm(created);
      if (press === 'tab' && tab) tab.location.href = appHref(scopedPath(`/issues/${created.key}`, scopeKeys));
      if (projectKey) writeRememberedProject(projectKey);
      setProjectId(null);
      setParentPick(null);
      setStartPick(null);
      setOnePr('inherit');
      setPriority('inherit');
      setPreApproval('inherit');
      setTitleLevel('tidy');
      setCategory(null);
      setHumanWork('inherit');
      setDesign(false);
      setTitle('');
      setDescription('');
      setReadyAt('');
      setDueAt('');
      setDatesOpen(false);
      setError(null);
      // Not awaited: the dialog closes at once while the board reloads.
      void onCreated(created, press);
      onClose();
    } catch (err) {
      tab?.close();
      setError(message(err));
    } finally {
      inFlight.current = false;
      setMode(null);
    }
  }

  // The chords act from anywhere in the dialog, the band's pills included. The
  // latest `submit` is read through a ref so the listener is bound once.
  const submitRef = useRef(submit);
  useEffect(() => {
    submitRef.current = submit;
  });
  useEffect(() => {
    if (!open) return;
    const onKeyDown = (e: KeyboardEvent) => {
      const press = fileChord(e);
      if (!press) return;
      // Only the dialog that answers Escape answers a chord: the one holding focus, else the last in
      // the row, and none under a dialog drawn over it.
      const panels = [...document.querySelectorAll('[aria-modal="true"]')];
      const mine = panelRef.current?.closest('[aria-modal="true"]');
      if (!modalAnswersKey(panels, document.activeElement, mine)) return;
      e.preventDefault();
      void submitRef.current(press);
    };
    document.addEventListener('keydown', onKeyDown);
    return () => document.removeEventListener('keydown', onKeyDown);
  }, [open]);

  // Project is the band under the title bar: the one thing to read before typing a word.
  const band = project ? (
    <ProjectChooser
      legend="Project"
      markSize="md"
      projects={projects}
      value={chosen}
      onChange={(id) => {
        setProjectId(id);
        setOnePr('inherit');
      }}
    />
  ) : undefined;

  return (
    <Modal
      open={open}
      onClose={onClose}
      title={newIssueTitle(type, project)}
      band={band}
      bandStyle={markVars(project?.color)}
    >
      <AttachmentDropZone
        editor={editorRef}
        onAppend={(text) => setDescription((d) => appendBlock(d, text))}
        disabled={projects.length === 0}
        projectId={chosen}
      >
        <div className="hatch-form hatch-newissue-form" ref={panelRef}>
          {projects.length === 0 ? (
            <EmptyState message="No projects yet. Make one on the Projects page first." />
          ) : (
            <>
              <div className="hatch-field-pair">
                <Field label="Type" as="div">
                  <TypeControl
                    issueKey=""
                    type={type}
                    busy={saving}
                    size="lg"
                    onChange={(next) => {
                      setType(next);
                      setOnePr('inherit');
                    }}
                  />
                </Field>
                <Field label="Category" as="div">
                  <CategoryControl
                    issueKey=""
                    category={shownCategory}
                    busy={saving}
                    size="lg"
                    label="Set the new issue's category"
                    onChange={setCategory}
                  />
                </Field>
              </div>

              <div className="hatch-newissue-title-row">
                <Field label="Title">
                  <input value={title} onChange={(e) => setTitle(e.target.value)} autoFocus={!coarse} />
                </Field>
                <TitleLevelControl
                  issueKey=""
                  titleLevel={titleLevel}
                  directory={directory}
                  busy={saving}
                  label="Set the new issue's title level"
                  onChange={setTitleLevel}
                />
              </div>

              {/* Two levels, one row: a classification decision taken with the type, so
                  it sits directly under the title. */}
              <div className="hatch-field-pair">
                <Field label="Priority" as="div">
                  <PriorityControl
                    issueKey=""
                    priority={priority === 'inherit' ? 'normal' : priority}
                    priorityOwn={priority}
                    priorityFrom={null}
                    directory={directory}
                    busy={saving}
                    size="lg"
                    onChange={setPriority}
                  />
                </Field>

                <Field label="Pre-approval" as="div">
                  <PreApprovalControl
                    issueKey=""
                    preApproval={clampedPreApproval === 'inherit' ? 'none' : clampedPreApproval}
                    preApprovalOwn={clampedPreApproval}
                    preApprovalFrom={null}
                    directory={directory}
                    canApprove={canApprove}
                    busy={saving}
                    size="lg"
                    onChange={setPreApproval}
                  />
                </Field>
              </div>

              <Field label="Description" as="div" hint="Markdown, rendered on the issue page.">
                <MarkdownEditor
                  value={description}
                  onChange={setDescription}
                  rows={6}
                  className="hatch-grows"
                  ariaLabel="Description"
                  handle={editorRef}
                  attachmentProjectId={chosen}
                  onCtrlEnter={() => void submitRef.current('file')}
                  onCtrlShiftEnter={() => void submitRef.current('open')}
                />
              </Field>

              <AttachmentList
                text={description}
                onDeleted={(id) => setDescription((d) => removeAttachmentLinks(d, id))}
                onDeleteError={setError}
              />

              {/* `as="div"` for the reason on the issue page's Parent field: the
                  popup would otherwise join the control's accessible name. */}
              {LEGAL_PARENT_TYPES[type].length > 0 && (
                <Field label="Parent" as="div" hint={parentHint(type)}>
                  <IssuePicker
                    label="Parent"
                    value={parent}
                    valueRow={picked}
                    candidates={parents}
                    emptyMessage={parentEmptyMessage(projectKey, type)}
                    homeProject={projectKey}
                    lookup={projectKey ? { projectIds: [], accept: parentLookupFilter(type) } : undefined}
                    onChange={async (_key, row) => setParentPick(row)}
                  />
                </Field>
              )}

              {/* Where it is filed. `as="div"` for the reason on Parent. The shelf is
                  empty here - only the columns an issue may start in are passed - so
                  the steps draw no "or park it". A refusal, WIP full included, comes
                  back as the server's own sentence on the error line. */}
              {starts.length > 0 && startId !== null && (
                <Field label="Starts in" as="div" hint="The column the new issue is filed in.">
                  <StatusSteps
                    statuses={starts}
                    statusId={startId}
                    onMove={setStartPick}
                    blocked={(column) => startBlocked(column, project)}
                    label="Choose the column the new issue starts in"
                  />
                </Field>
              )}

              <WhoWorksItField value={humanWork} directory={directory} onChange={setHumanWork} />

              <DesignField value={design} directory={directory} onChange={setDesign} />

              <OnePrField
                type={type}
                projectKey={projectKey}
                enforced={enforced}
                value={onePr}
                busy={saving}
                onChange={setOnePr}
              />

              {/* Both optional, and both usually left empty, so they are folded. They
                  are here rather than behind a second visit because the moment worth
                  setting a ready date is the moment the thing is thought of - buy a
                  certificate today, file the renewal for next August before closing
                  the tab. Folded, not removed: the fields stay mounted and a date set
                  is named on the heading. */}
              <DatesSection open={datesOpen} onOpenChange={setDatesOpen} readyAt={readyAt} dueAt={dueAt}>
                <MomentField
                  label="Ready to start"
                  hint="The card is folded off the board until this day."
                  value={readyAt}
                  onChange={setReadyAt}
                />
                <MomentField label="Due" value={dueAt} onChange={setDueAt} />
              </DatesSection>

              {error && <p className="text-danger">{error}</p>}
            </>
          )}

          <div className="hatch-form-actions hatch-newissue-actions">
            {keyPreview && (
              <span className="hatch-key-preview" title={PROBABLE_KEY_HINT}>
                {keyPreview}
              </span>
            )}
            <div className="hatch-newissue-actions__buttons">
              <Button onClick={onClose}>Cancel</Button>
              {projects.length > 0 && (
                <>
                  <Button
                    variant="primary"
                    className="hatch-newissue-file"
                    style={markVars(project?.color)}
                    loading={mode === 'file'}
                    disabled={chosen === null || (saving && mode !== 'file')}
                    onClick={() => void submit('file')}
                  >
                    File it
                  </Button>
                  <Button
                    variant="primary"
                    className="hatch-newissue-file"
                    style={markVars(project?.color)}
                    loading={mode === 'open'}
                    disabled={chosen === null || (saving && mode !== 'open')}
                    onClick={() => void submit('open')}
                  >
                    File and open
                  </Button>
                  <Button
                    variant="primary"
                    className="hatch-newissue-file"
                    style={markVars(project?.color)}
                    loading={mode === 'tab'}
                    disabled={chosen === null || (saving && mode !== 'tab')}
                    onClick={() => void submit('tab')}
                  >
                    File and open in new tab
                  </Button>
                </>
              )}
            </div>
          </div>
        </div>
      </AttachmentDropZone>
    </Modal>
  );
}
