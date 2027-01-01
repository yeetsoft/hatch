import { Button } from '@hatch/ui';
import { statusVars } from '../lib/color';
import { canSplit } from '../lib/split';
import { inheritedSentences } from '../lib/inherited';
import { TrunkFixControl } from './TrunkFixControl';
import { DesignControl } from './DesignControl';
import { HumanWorkControl, type HumanWork } from './HumanWorkControl';
import { LocalModelControl, type LocalModel } from './LocalModelControl';
import { PreApprovalControl, type PreApprovalOwn } from './PreApprovalControl';
import { PriorityControl, type PriorityOwn } from './PriorityControl';
import { StatusPicker } from './StatusPicker';
import { CategoryControl, type Category } from './CategoryControl';
import { TitleLevelControl, type TitleLevel } from './TitleLevelControl';
import type { AssigneeDirectory, Issue, Status } from '../types';

/**
 * Where this issue stands and how it is carried: the column it is in, how
 * urgent it is, and how much of its approval is banked.
 *
 * Status was a <select> in a row of five pickers, which made "what is the state
 * of this thing" - the first question anybody opens an issue with - the same
 * size as its ready date. Here it is the page's own band: the column it is in,
 * in that column's colour, as a pill that opens the board's columns on a press
 * - the same StatusPicker the board peek uses, so the two screens cannot
 * disagree about what is on offer. Priority, Pre-approval, Local model, Human
 * work, Design, Fixes the trunk and Title level are its peers and sit beside it, at the same
 * size; the peek draws the first four, and not Title level.
 *
 * Each control opens its own band under the row (`order: 1; flex-basis: 100%`,
 * see App.css), so the eight are direct children of the bar rather than
 * wrapped with their labels.
 */
export function IssueStatusBar({
  issue,
  statuses,
  directory,
  canApprove,
  priorityBusy,
  preApprovalBusy,
  localModelBusy,
  humanWorkBusy,
  designBusy,
  trunkFixBusy,
  titleLevelBusy,
  categoryBusy,
  onMove,
  onRemand,
  onSplit,
  blocked,
  onPriority,
  onPreApproval,
  onLocalModel,
  onHumanWork,
  onDesign,
  onTrunkFix,
  onTitleLevel,
  onCategory,
}: {
  issue: Issue;
  statuses: Status[];
  /** Everybody who could own an issue, and who the caller is. Null while it is
      still loading. */
  directory: AssigneeDirectory | null;
  /** Whether the caller may set or lower preapproved on this issue's project. */
  canApprove: boolean;
  priorityBusy: boolean;
  preApprovalBusy: boolean;
  localModelBusy: boolean;
  humanWorkBusy: boolean;
  designBusy: boolean;
  trunkFixBusy: boolean;
  titleLevelBusy: boolean;
  categoryBusy: boolean;
  onMove: (statusId: number) => void;
  /** Remand this issue to a dream in a deferred column. */
  onRemand?: (statusId: number) => void;
  /** Split this epic at its blocker. Offered on an epic, and on an open ticket the board calls stuck. */
  onSplit?: () => void;
  /** Why a move into this column is refused, or null where it is allowed. */
  blocked: (status: Status) => string | null;
  onPriority: (priority: PriorityOwn) => void;
  onPreApproval: (level: PreApprovalOwn) => void;
  onLocalModel: (level: LocalModel) => void;
  onHumanWork: (value: HumanWork) => void;
  onDesign: (on: boolean) => void;
  onTrunkFix: (on: boolean) => void;
  onTitleLevel: (level: TitleLevel) => void;
  onCategory: (category: Category) => void;
}) {
  const current = statuses.find((s) => s.id === issue.statusId);
  const said = inheritedSentences(issue, issue.projectKey);

  return (
    <section className="hatch-status-bar" style={statusVars(current?.color)} aria-label="Status">
      <span className="hatch-status-bar-label">Status</span>
      {current ? (
        // Keyed so following a parent or child link, which keeps this page
        // mounted, never carries an open band across issues.
        <StatusPicker
          key={issue.key}
          issueKey={issue.key}
          status={current}
          statuses={statuses}
          size="lg"
          onMove={onMove}
          onRemand={onRemand}
          blocked={blocked}
        />
      ) : (
        <span className="text-muted">unknown</span>
      )}
      {onSplit && canSplit(issue.type, current, issue.stuck, issue.childKeys.length > 0 || !!issue.childBeyondScope) && (
        <Button onClick={onSplit}>Split</Button>
      )}

      <span className="hatch-status-bar-label" id="priority">
        Priority
      </span>
      <PriorityControl
        key={`priority-${issue.key}`}
        size="lg"
        issueKey={issue.key}
        priority={issue.priority}
        priorityOwn={issue.priorityOwn}
        priorityFrom={issue.priorityFrom}
        passedOver={said.priority}
        directory={directory}
        busy={priorityBusy}
        onChange={onPriority}
      />

      <span className="hatch-status-bar-label" id="preapproval">
        Pre-approval
      </span>
      <PreApprovalControl
        key={`preapproval-${issue.key}`}
        size="lg"
        issueKey={issue.key}
        preApproval={issue.preApproval}
        preApprovalOwn={issue.preApprovalOwn}
        preApprovalFrom={issue.preApprovalFrom}
        passedOver={said.preApproval}
        canApprove={canApprove}
        directory={directory}
        busy={preApprovalBusy}
        onChange={onPreApproval}
      />

      <span className="hatch-status-bar-label">Local model</span>
      <LocalModelControl
        key={`localmodel-${issue.key}`}
        size="lg"
        issueKey={issue.key}
        localModel={issue.localModel}
        localModelOwn={issue.localModelOwn}
        localModelFrom={issue.localModelFrom}
        directory={directory}
        busy={localModelBusy}
        onChange={onLocalModel}
      />

      <span className="hatch-status-bar-label">Human work</span>
      <HumanWorkControl
        key={`humanwork-${issue.key}`}
        size="lg"
        issueKey={issue.key}
        humanWork={issue.humanWork}
        humanWorkOwn={issue.humanWorkOwn}
        humanWorkFrom={issue.humanWorkFrom}
        directory={directory}
        busy={humanWorkBusy}
        onChange={onHumanWork}
      />

      <span className="hatch-status-bar-label">Design</span>
      <DesignControl
        key={`design-${issue.key}`}
        size="lg"
        issueKey={issue.key}
        design={issue.design ?? false}
        directory={directory}
        busy={designBusy}
        onChange={onDesign}
      />

      <span className="hatch-status-bar-label">Fixes the trunk</span>
      <TrunkFixControl
        key={`trunkfix-${issue.key}`}
        issue={issue}
        status={current}
        directory={directory}
        busy={trunkFixBusy}
        onChange={onTrunkFix}
      />

      <span className="hatch-status-bar-label">Title level</span>
      <TitleLevelControl
        key={`titlelevel-${issue.key}`}
        size="lg"
        issueKey={issue.key}
        titleLevel={issue.titleLevel ?? 'tidy'}
        titleStandIn={issue.titleStandIn ?? false}
        directory={directory}
        busy={titleLevelBusy}
        onChange={onTitleLevel}
      />

      <span className="hatch-status-bar-label">Category</span>
      <CategoryControl
        key={`category-${issue.key}`}
        size="lg"
        issueKey={issue.key}
        category={issue.category ?? 'none'}
        busy={categoryBusy}
        onChange={onCategory}
      />
    </section>
  );
}
