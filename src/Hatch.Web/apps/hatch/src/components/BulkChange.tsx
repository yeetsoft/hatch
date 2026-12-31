import { useId, useMemo, useState } from 'react';
import { Button, Card, Field } from '@hatch/ui';
import { bulkEditIssues } from '../api/client';
import { IssuePicker } from './IssuePicker';
import { MomentField } from './MomentField';
import { ProjectChooser } from './ProjectChooser';
import {
  KEEP,
  MAX_BULK,
  PICK,
  buildBulkEdit,
  isEmptyForm,
  movedOutOfScope,
  parentMode,
  parentModeValue,
  summarize,
} from '../lib/bulk';
import type { BulkForm, ParentMode } from '../lib/bulk';
import { message } from '../lib/errors';
import { CATEGORIES } from '../lib/category';
import { HUMAN_WORK_VALUES } from '../lib/humanWork';
import { PRE_APPROVAL_OWN_LEVELS } from '../lib/preApproval';
import type { PreApprovalOwn } from '../lib/preApproval';
import { PRIORITY_OWN_LEVELS } from '../lib/priority';
import type { PriorityOwn } from '../lib/priority';
import { bulkApprovalBlocked, bulkBlocked } from '../lib/protectedColumns';
import { ISSUE_TYPES } from '../types';
import type { Category, HumanWork, IssueBulkResult, IssueCard, IssueType, Project, Status } from '../types';

/** The lookup finds any issue in the tab's scope, so nothing is filtered out of what it turns up. */
const acceptAny = () => true;

/**
 * A parent field's two fixed choices and "An issue", with a picker drawn beside
 * the select once "An issue" is chosen. The picker finds an issue closed long
 * ago by key, number or title words; `scopeIds` bounds it to the tab's
 * projects, none meaning every project.
 */
export function BulkParentChoice({
  value,
  onChange,
  selectLabel,
  pickerLabel,
  keepLabel,
  candidates,
  scopeIds,
}: {
  value: string;
  onChange: (value: string) => void;
  selectLabel: string;
  pickerLabel: string;
  keepLabel: string;
  candidates: IssueCard[];
  scopeIds: number[];
}) {
  const mode = parentMode(value);
  return (
    <div className="hatch-bulk-parent">
      <select aria-label={selectLabel} value={mode} onChange={(e) => onChange(parentModeValue(e.target.value as ParentMode, value))}>
        <option value="keep">{keepLabel}</option>
        <option value="none">— no parent —</option>
        <option value="issue">An issue</option>
      </select>
      {mode === 'issue' && (
        <IssuePicker
          label={pickerLabel}
          value={value === PICK ? null : value}
          allowNone={false}
          placeholder="Choose an issue…"
          candidates={candidates}
          emptyMessage="Nothing in this scope yet."
          lookup={{ projectIds: scopeIds, accept: acceptAny }}
          onChange={async (key) => onChange(key)}
        />
      )}
    </div>
  );
}

/**
 * Change one thing about every ticked issue. The request names the ticked keys,
 * rather than a query to be run again, on purpose: what gets edited is exactly
 * what was on screen when Apply was pressed, so an issue filed in between
 * cannot be swept into an edit nobody saw.
 *
 * The form's own state is the page's (`form`), so it survives a search that
 * runs again beneath it.
 */
export function BulkChange({
  form,
  onForm,
  selected,
  statuses,
  projects,
  scopeIds,
  candidates,
  onApplied,
  onClose,
}: {
  form: BulkForm;
  onForm: (form: BulkForm) => void;
  /** The ticked issues' cards. */
  selected: IssueCard[];
  statuses: Status[];
  /** Every project, whatever the scope: an issue may be moved out of it. */
  projects: Project[];
  scopeIds: number[];
  /** The loaded hits' cards, for the parent picker to list before a lookup. */
  candidates: IssueCard[];
  onApplied: (result: IssueBulkResult) => void;
  onClose: () => void;
}) {
  const [applying, setApplying] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const descendantsName = useId();
  const projectsByKey = useMemo(() => new Map(projects.map((p) => [p.key, p])), [projects]);

  const request = buildBulkEdit(
    selected.map((i) => i.key),
    form,
  );
  const tooMany = selected.length > MAX_BULK;
  const selectedStatus = form.statusId === '' ? null : statuses.find((s) => s.id === form.statusId) ?? null;
  const statusBlockedReason = selectedStatus ? bulkBlocked(selectedStatus, selected, projectsByKey) : null;

  // The route asks the approver gate of the project an issue lands in, so a move
  // into another project is checked against that one.
  const moveInto = form.projectId === KEEP ? null : projects.find((p) => p.id === form.projectId) ?? null;
  const preApprovalBlockedReason =
    form.preApproval === KEEP ? null : bulkApprovalBlocked(form.preApproval, selected, projectsByKey, moveInto);

  async function apply() {
    if (!request || tooMany) return;
    setApplying(true);
    try {
      const result = await bulkEditIssues(request);
      setError(null);
      onApplied(result);
    } catch (err) {
      setError(message(err));
    } finally {
      setApplying(false);
    }
  }

  return (
    <Card className="hatch-bulk-change">
      <h2 className="hatch-section-title">Change</h2>
      <div className="hatch-field-grid">
        <Field label="Type">
          <select value={form.type} onChange={(e) => onForm({ ...form, type: e.target.value as IssueType | '' })}>
            <option value="">— leave alone —</option>
            {ISSUE_TYPES.map((t) => (
              <option key={t} value={t}>
                {t}
              </option>
            ))}
          </select>
        </Field>

        <Field label="Status" error={statusBlockedReason}>
          <select
            value={form.statusId}
            onChange={(e) => onForm({ ...form, statusId: e.target.value === '' ? '' : Number(e.target.value) })}
          >
            <option value="">— leave alone —</option>
            {statuses.map((s) => {
              const reason = bulkBlocked(s, selected, projectsByKey);
              return (
                <option key={s.id} value={s.id} disabled={reason !== null} title={reason ?? undefined}>
                  {s.name}
                </option>
              );
            })}
          </select>
        </Field>

        <Field label="Parent" as="div">
          <BulkParentChoice
            value={form.parent}
            onChange={(parent) => onForm({ ...form, parent })}
            selectLabel="Parent change"
            pickerLabel="Parent change issue"
            keepLabel="— leave alone —"
            candidates={candidates}
            scopeIds={scopeIds}
          />
        </Field>

        <Field label="Priority">
          <select
            value={form.priority}
            onChange={(e) => onForm({ ...form, priority: e.target.value as PriorityOwn | typeof KEEP })}
          >
            <option value={KEEP}>— leave alone —</option>
            {PRIORITY_OWN_LEVELS.map((level) => (
              <option key={level.name} value={level.name} title={level.title}>
                {level.word}
              </option>
            ))}
          </select>
        </Field>

        <Field label="Pre-approval" error={preApprovalBlockedReason}>
          <select
            value={form.preApproval}
            onChange={(e) => onForm({ ...form, preApproval: e.target.value as PreApprovalOwn | typeof KEEP })}
          >
            <option value={KEEP}>— leave alone —</option>
            {PRE_APPROVAL_OWN_LEVELS.map((level) => {
              const reason = bulkApprovalBlocked(level.name, selected, projectsByKey, moveInto);
              return (
                <option key={level.name} value={level.name} disabled={reason !== null} title={reason ?? level.title}>
                  {level.word}
                </option>
              );
            })}
          </select>
        </Field>

        <Field label="Human work">
          <select
            value={form.humanWork}
            onChange={(e) => onForm({ ...form, humanWork: e.target.value as HumanWork | typeof KEEP })}
          >
            <option value={KEEP}>— leave alone —</option>
            {HUMAN_WORK_VALUES.map((value) => (
              <option key={value.name} value={value.name} title={value.title}>
                {value.word}
              </option>
            ))}
          </select>
        </Field>

        <Field label="Category">
          <select
            value={form.category}
            onChange={(e) => onForm({ ...form, category: e.target.value as Category | typeof KEEP })}
          >
            <option value={KEEP}>— leave alone —</option>
            {CATEGORIES.map((category) => (
              <option key={category.name} value={category.name} title={category.says}>
                {category.word}
              </option>
            ))}
          </select>
        </Field>

        <ProjectChooser
          legend="Project"
          projects={projects}
          value={form.projectId === KEEP ? null : form.projectId}
          keepLabel="Keep"
          onKeep={() => onForm({ ...form, projectId: KEEP })}
          onChange={(id) => onForm({ ...form, projectId: id })}
        />

        {form.projectId !== KEEP && (
          <fieldset className="hatch-move-descendants">
            <label>
              <input
                type="radio"
                name={descendantsName}
                checked={form.moveDescendants}
                onChange={() => onForm({ ...form, moveDescendants: true })}
              />
              Move the issues under them too
            </label>
            <label>
              <input
                type="radio"
                name={descendantsName}
                checked={!form.moveDescendants}
                onChange={() => onForm({ ...form, moveDescendants: false })}
              />
              Leave them where they are, still under their parent
            </label>
          </fieldset>
        )}

        {/* The tick is what separates "leave this alone" from "clear it" -
            an empty date field cannot say both, and the difference is the
            one that would quietly wipe a column of due dates. */}
        <div className="hatch-dated-field">
          <label className="hatch-change-toggle">
            <input
              type="checkbox"
              checked={form.setReady}
              onChange={(e) => onForm({ ...form, setReady: e.target.checked })}
            />
            Change the ready date
          </label>
          {form.setReady && (
            <MomentField
              label="Ready"
              hint="Leave the date empty to take it off."
              value={form.readyAt}
              onChange={(readyAt) => onForm({ ...form, readyAt })}
            />
          )}
        </div>

        <div className="hatch-dated-field">
          <label className="hatch-change-toggle">
            <input
              type="checkbox"
              checked={form.setDue}
              onChange={(e) => onForm({ ...form, setDue: e.target.checked })}
            />
            Change the due date
          </label>
          {form.setDue && (
            <MomentField
              label="Due"
              hint="Leave the date empty to take it off."
              value={form.dueAt}
              onChange={(dueAt) => onForm({ ...form, dueAt })}
            />
          )}
        </div>
      </div>

      {error && <p className="text-danger">{error}</p>}
      {tooMany && (
        <p className="text-danger">
          {selected.length} are ticked. One bulk edit takes {MAX_BULK} at most: untick some, or narrow the search.
        </p>
      )}

      <div className="hatch-form-actions">
        <Button onClick={onClose}>Stop bulk edit</Button>
        <Button variant="primary" loading={applying} disabled={!request || tooMany} onClick={() => void apply()}>
          {isEmptyForm(form) ? 'Nothing to apply' : selected.length === 0 ? 'Apply' : `Apply to ${selected.length}`}
        </Button>
        {selected.length === 0 && <span className="text-muted">Tick the issues to change.</span>}
      </div>
    </Card>
  );
}

/** What an Apply did: the counts, each issue refused and why, each issue moved to a new key, and the ones that left the tab's scope. */
export function BulkOutcome({
  result,
  inScope,
}: {
  result: IssueBulkResult;
  inScope: (projectKey: string) => boolean;
}) {
  const leftScope = movedOutOfScope(result.rekeyed, inScope);
  return (
    <Card>
      <div className="hatch-bulk-outcome">
        <p>{summarize(result)}</p>
        {leftScope.length > 0 && (
          <p>
            Left this tab's scope:{' '}
            {leftScope.map((key, n) => (
              <span key={key}>
                {n > 0 && ', '}
                <code>{key}</code>
              </span>
            ))}
          </p>
        )}
        {result.failures.length > 0 && (
          <ul className="hatch-bulk-failures">
            {result.failures.map((failure) => (
              <li key={failure.key}>
                <code>{failure.key}</code> — {failure.reason}
              </li>
            ))}
          </ul>
        )}
        {result.rekeyed.length > 0 && (
          <ul className="hatch-bulk-rekeyed">
            {result.rekeyed.map((pair) => (
              <li key={pair.from}>
                <code>{pair.from}</code> → <code>{pair.to}</code>
              </li>
            ))}
          </ul>
        )}
      </div>
    </Card>
  );
}
