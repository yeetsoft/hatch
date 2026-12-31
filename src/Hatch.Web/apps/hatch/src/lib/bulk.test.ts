import { describe, expect, it } from 'vitest';
import {
  EMPTY_FORM,
  KEEP,
  PICK,
  buildBulkEdit,
  isEmptyForm,
  movedOutOfScope,
  parentMode,
  parentModeValue,
  summarize,
} from './bulk';
import type { BulkForm } from './bulk';

const form = (over: Partial<BulkForm> = {}): BulkForm => ({ ...EMPTY_FORM, ...over });
const KEYS = ['AER-1', 'AER-2'];

describe('buildBulkEdit', () => {
  it('sends nothing when nothing was chosen', () => {
    expect(buildBulkEdit([], form({ statusId: 3 }))).toBeNull();
    expect(buildBulkEdit(KEYS, EMPTY_FORM)).toBeNull();
  });

  /* The property the whole module exists for. A field left alone must not
     appear in the body at all - an empty string there is the clear, and a form
     that sends one it did not mean outdents fifty issues without erroring. */
  it('names only the fields that were touched', () => {
    expect(buildBulkEdit(KEYS, form({ statusId: 3 }))).toEqual({ keys: KEYS, statusId: 3 });
  });

  it('carries a new type and a new column together', () => {
    expect(buildBulkEdit(KEYS, form({ type: 'bug', statusId: 3 }))).toEqual({
      keys: KEYS,
      type: 'bug',
      statusId: 3,
    });
  });

  it('sends a new parent as its key', () => {
    expect(buildBulkEdit(KEYS, form({ parent: 'AER-9' }))?.parentKey).toBe('AER-9');
  });

  it('sends a parent from another project untouched', () => {
    expect(buildBulkEdit(['AER-1', 'AER-2'], form({ parent: 'HATCH-9' }))).toEqual({
      keys: ['AER-1', 'AER-2'],
      parentKey: 'HATCH-9',
    });
  });

  it('sends the empty string when the parent is being cleared', () => {
    expect(buildBulkEdit(KEYS, form({ parent: '' }))?.parentKey).toBe('');
  });

  it('leaves parentKey off entirely when the parent is being left alone', () => {
    const request = buildBulkEdit(KEYS, form({ parent: KEEP, statusId: 3 }))!;
    expect('parentKey' in request).toBe(false);
  });

  it('sends a date only when its box is ticked, and the empty string clears it', () => {
    expect(buildBulkEdit(KEYS, form({ setDue: true, dueAt: '2027-09-01' }))?.dueAt).toBe('2027-09-01');
    expect(buildBulkEdit(KEYS, form({ setDue: true, dueAt: '' }))?.dueAt).toBe('');
  });

  /* A date typed and then unticked is a date nobody meant to send. The value is
     kept in the form so unticking is undoable, and dropped here. */
  it('ignores a date that was typed and then unticked', () => {
    const request = buildBulkEdit(KEYS, form({ setDue: false, dueAt: '2027-09-01', statusId: 3 }))!;
    expect('dueAt' in request).toBe(false);
  });

  it('carries both dates when both are being set', () => {
    const request = buildBulkEdit(KEYS, form({ setReady: true, readyAt: '2027-08-15', setDue: true, dueAt: '' }))!;
    expect(request.readyAt).toBe('2027-08-15');
    expect(request.dueAt).toBe('');
  });

  it('sends the project and moveDescendants together once a project is chosen', () => {
    expect(buildBulkEdit(KEYS, form({ projectId: 7, moveDescendants: true }))).toEqual({
      keys: KEYS,
      projectId: 7,
      moveDescendants: true,
    });
    expect(buildBulkEdit(KEYS, form({ projectId: 7, moveDescendants: false }))).toEqual({
      keys: KEYS,
      projectId: 7,
      moveDescendants: false,
    });
  });

  it('leaves projectId and moveDescendants off entirely when the project is being left alone', () => {
    const request = buildBulkEdit(KEYS, form({ projectId: KEEP, statusId: 3 }))!;
    expect('projectId' in request).toBe(false);
    expect('moveDescendants' in request).toBe(false);
  });
});

describe('the priority, pre-approval and human work edits', () => {
  it('leaves all three off the body when they are left alone', () => {
    const request = buildBulkEdit(KEYS, form({ statusId: 3 }))!;
    expect('priority' in request).toBe(false);
    expect('preApproval' in request).toBe(false);
    expect('humanWork' in request).toBe(false);
    expect(JSON.stringify(request)).not.toContain(KEEP);
  });

  it('is not empty for any one of them alone, and sends only that one', () => {
    expect(buildBulkEdit(KEYS, form({ priority: 'expedited' }))).toEqual({ keys: KEYS, priority: 'expedited' });
    expect(buildBulkEdit(KEYS, form({ preApproval: 'express' }))).toEqual({ keys: KEYS, preApproval: 'express' });
    expect(buildBulkEdit(KEYS, form({ humanWork: 'human' }))).toEqual({ keys: KEYS, humanWork: 'human' });
    expect(buildBulkEdit(KEYS, form({ humanWork: 'local' }))).toEqual({ keys: KEYS, humanWork: 'local' });
    expect(isEmptyForm(form({ priority: 'paused' }))).toBe(false);
    expect(isEmptyForm(form({ preApproval: 'none' }))).toBe(false);
    expect(isEmptyForm(form({ humanWork: 'agent' }))).toBe(false);
  });

  it('sends inherit by name, never as the empty string', () => {
    const request = buildBulkEdit(KEYS, form({ priority: 'inherit', preApproval: 'inherit', humanWork: 'inherit' }))!;
    expect(request).toEqual({ keys: KEYS, priority: 'inherit', preApproval: 'inherit', humanWork: 'inherit' });
    expect(Object.values(request)).not.toContain('');
  });

  it('carries all three and a column in one request', () => {
    expect(
      buildBulkEdit(KEYS, form({ statusId: 3, priority: 'low', preApproval: 'preapproved', humanWork: 'agent' })),
    ).toEqual({ keys: KEYS, statusId: 3, priority: 'low', preApproval: 'preapproved', humanWork: 'agent' });
  });
});

describe('the category edit', () => {
  it('stays off the body when left alone', () => {
    expect('category' in buildBulkEdit(KEYS, form({ statusId: 3 }))!).toBe(false);
  });

  it('is not empty alone, and sends the name, none included', () => {
    expect(buildBulkEdit(KEYS, form({ category: 'bug' }))).toEqual({ keys: KEYS, category: 'bug' });
    expect(buildBulkEdit(KEYS, form({ category: 'feature' }))).toEqual({ keys: KEYS, category: 'feature' });
    expect(buildBulkEdit(KEYS, form({ category: 'none' }))).toEqual({ keys: KEYS, category: 'none' });
    expect(isEmptyForm(form({ category: 'none' }))).toBe(false);
  });
});

describe('the parent edit, half chosen', () => {
  it('never sends the half-chosen state', () => {
    expect(buildBulkEdit(KEYS, form({ parent: PICK }))).toBeNull();
    const request = buildBulkEdit(KEYS, form({ parent: PICK, statusId: 3 }))!;
    expect(request).not.toHaveProperty('parentKey');
    expect(JSON.stringify(request)).not.toContain(PICK);
  });

  it('sends a key, and still sends the empty string to clear', () => {
    expect(buildBulkEdit(KEYS, form({ parent: 'AER-9' }))!.parentKey).toBe('AER-9');
    expect(buildBulkEdit(KEYS, form({ parent: '' }))!.parentKey).toBe('');
  });
});

describe('parentMode', () => {
  it('names the three choices', () => {
    expect(parentMode(KEEP)).toBe('keep');
    expect(parentMode('')).toBe('none');
    expect(parentMode(PICK)).toBe('issue');
    expect(parentMode('AER-9')).toBe('issue');
  });

  it('round-trips each mode', () => {
    for (const mode of ['keep', 'none', 'issue'] as const) {
      expect(parentMode(parentModeValue(mode, KEEP))).toBe(mode);
      expect(parentMode(parentModeValue(mode, 'AER-9'))).toBe(mode);
    }
  });

  it('keeps a key already held when "an issue" is chosen again, and otherwise waits for a pick', () => {
    expect(parentModeValue('issue', 'AER-9')).toBe('AER-9');
    expect(parentModeValue('issue', PICK)).toBe(PICK);
    expect(parentModeValue('issue', KEEP)).toBe(PICK);
    expect(parentModeValue('issue', '')).toBe(PICK);
    expect(parentModeValue('keep', 'AER-9')).toBe(KEEP);
    expect(parentModeValue('none', 'AER-9')).toBe('');
  });
});

describe('isEmptyForm', () => {
  it('is true only for a form that would change nothing', () => {
    expect(isEmptyForm(EMPTY_FORM)).toBe(true);
    expect(isEmptyForm(form({ parent: PICK }))).toBe(true);
    expect(isEmptyForm(form({ type: 'task' }))).toBe(false);
    expect(isEmptyForm(form({ parent: '' }))).toBe(false);
    expect(isEmptyForm(form({ setReady: true }))).toBe(false);
    expect(isEmptyForm(form({ projectId: 7 }))).toBe(false);
  });
});

describe('summarize', () => {
  it('says only what happened', () => {
    expect(summarize({ changed: ['AER-1'], unchanged: [], failures: [], rekeyed: [] })).toBe('1 changed');
  });

  it('says the boring parts too, because they are the answer to "why did nothing happen"', () => {
    expect(
      summarize({
        changed: [],
        unchanged: ['AER-1', 'AER-2'],
        failures: [{ key: 'AER-3', reason: 'a task hangs under a story' }],
        rekeyed: [],
      }),
    ).toBe('0 changed, 2 already like that, 1 refused');
  });

  it('says how many moved to the new project, when any did', () => {
    expect(
      summarize({
        changed: ['AER-1'],
        unchanged: [],
        failures: [],
        rekeyed: [{ from: 'AER-1', to: 'BER-5' }],
      }),
    ).toBe('1 changed, 1 moved to BER');
  });
});

describe('movedOutOfScope', () => {
  const inAer = (key: string): boolean => key === 'AER';

  it('names nothing when nothing was moved', () => {
    expect(movedOutOfScope([], inAer)).toEqual([]);
  });

  it('names only the keys that landed outside the scope', () => {
    const rekeyed = [
      { from: 'FIL-1', to: 'AER-7' },
      { from: 'AER-2', to: 'FIL-3' },
    ];
    expect(movedOutOfScope(rekeyed, inAer)).toEqual(['FIL-3']);
  });

  it('names nothing when everything is in scope', () => {
    expect(movedOutOfScope([{ from: 'AER-2', to: 'FIL-3' }], () => true)).toEqual([]);
  });
});
