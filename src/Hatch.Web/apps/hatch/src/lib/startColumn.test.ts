import { describe, expect, it } from 'vitest';
import { startBlocked, startColumns, startInForce, statusIdToFile } from './startColumn';
import type { Status } from '../types';

const status = (id: number, sortOrder: number, opts: Partial<Status> = {}): Status => ({
  id,
  name: `status-${id}`,
  sortOrder,
  isTerminal: false,
  isDeferred: false,
  isWip: false,
  expressSkips: false,
  parentPulls: false,
  agentFiles: false,
  isImplementation: false,
  isProtected: false,
  mergesPullRequest: false,
  runnerTags: [],
  color: '#6b7280',
  ...opts,
});

const DRAFT = status(1, 0);
const TODO = status(2, 1);
const APPROVED = status(3, 2, { isProtected: true });
const MERGING = status(4, 3, { isProtected: true, mergesPullRequest: true });
const DONE = status(5, 4, { isTerminal: true });
const SHELVED = status(6, 5, { isDeferred: true });

const ALL = [DONE, SHELVED, APPROVED, DRAFT, MERGING, TODO];
const MAY = { canApprove: true };
const MAY_NOT = { canApprove: false };

describe('startColumns', () => {
  it('drops the deferred and terminal columns and keeps board order', () => {
    expect(startColumns(ALL).map((s) => s.id)).toEqual([1, 2, 3, 4]);
  });
});

describe('startBlocked', () => {
  it('blocks a protected column for a project the caller may not approve in', () => {
    expect(startBlocked(APPROVED, MAY_NOT)).toMatch(/owner or approver/);
    expect(startBlocked(APPROVED, null)).toMatch(/owner or approver/);
    expect(startBlocked(APPROVED, undefined)).toMatch(/owner or approver/);
  });

  it('allows a protected column for an owner or approver', () => {
    expect(startBlocked(APPROVED, MAY)).toBeNull();
  });

  it('does not apply the merge gate: a new issue has no pull request to lack', () => {
    expect(startBlocked(MERGING, MAY)).toBeNull();
  });

  it('never blocks an ordinary column', () => {
    expect(startBlocked(TODO, MAY_NOT)).toBeNull();
  });
});

describe('startInForce', () => {
  const starts = startColumns(ALL);

  it('is the leftmost with no pick', () => {
    expect(startInForce(starts, null, MAY_NOT)).toBe(1);
  });

  it('keeps a pick that is allowed', () => {
    expect(startInForce(starts, 2, MAY_NOT)).toBe(2);
    expect(startInForce(starts, 3, MAY)).toBe(3);
  });

  it('falls back to the leftmost where the pick is blocked for the project', () => {
    expect(startInForce(starts, 3, MAY_NOT)).toBe(1);
  });

  it('falls back to the leftmost where the pick is not offered at all', () => {
    expect(startInForce(starts, 5, MAY)).toBe(1);
    expect(startInForce(starts, 6, MAY)).toBe(1);
  });

  it('is null where no column may be started in', () => {
    expect(startInForce([], null, MAY)).toBeNull();
  });
});

describe('statusIdToFile', () => {
  const starts = startColumns(ALL);

  it('sends nothing for the leftmost, so an untouched dialog sends what it always has', () => {
    expect(statusIdToFile(starts, 1)).toBeUndefined();
  });

  it('sends the column when it is not the leftmost', () => {
    expect(statusIdToFile(starts, 2)).toBe(2);
  });

  it('sends nothing where there is no column', () => {
    expect(statusIdToFile([], null)).toBeUndefined();
  });
});
