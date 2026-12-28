import { describe, expect, it } from 'vitest';
import { ISSUE_TYPES, LEGAL_PARENT_TYPES } from '../types';
import { ISSUE_TYPE_ROWS, issueTypeRow } from './issueType';

describe('ISSUE_TYPE_ROWS', () => {
  it('has one row per type, in ISSUE_TYPES order', () => {
    expect(ISSUE_TYPE_ROWS.map((row) => row.name)).toEqual(ISSUE_TYPES);
  });

  it('gives each type its own picture, and a disc only to bug, reflection, brainstorm, screening and shaping', () => {
    expect(new Set(ISSUE_TYPE_ROWS.map((row) => row.picture)).size).toBe(ISSUE_TYPES.length);
    const discs = ISSUE_TYPE_ROWS.filter((row) => row.outline === 'disc').map((row) => row.name);
    expect(discs.sort()).toEqual(['brainstorm', 'bug', 'reflection', 'screening', 'shaping']);
  });

  it('says what each type is, and prints its own name', () => {
    for (const row of ISSUE_TYPE_ROWS) {
      expect(row.title.length).toBeGreaterThan(0);
      expect(row.word).toBe(row.name);
      expect(row.class).toBe(row.name);
    }
  });

  it('finds a row by type', () => {
    expect(issueTypeRow('bug').picture).toBe('beetle');
    expect(issueTypeRow('bug').outline).toBe('disc');
  });
});

describe('the todo', () => {
  // A todo is added to a list and is never filed, retyped or picked on the board, so no
  // picker may offer it.
  it('is not a type the board offers', () => {
    expect(ISSUE_TYPES as string[]).not.toContain('todo');
    expect(ISSUE_TYPE_ROWS.map((row) => row.name as string)).not.toContain('todo');
    expect(Object.keys(LEGAL_PARENT_TYPES)).not.toContain('todo');
    for (const parents of Object.values(LEGAL_PARENT_TYPES)) expect(parents as string[]).not.toContain('todo');
  });
});
