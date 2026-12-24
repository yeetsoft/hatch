import { describe, expect, it } from 'vitest';
import { HttpError } from './errors';
import { hasLadder, isStale, ladderClears, ladderDirty, ladderFaults, ladderStamp } from './ladderEditor';
import type { ProjectLadder } from '../types';

const ladder = (over: Partial<ProjectLadder> = {}): ProjectLadder => ({
  version: 0,
  stages: {},
  levels: {},
  yaml: '',
  updatedAt: null,
  updatedBy: null,
  ...over,
});
const written = ladder({ version: 3, yaml: 'levels:\n  1:\n    name: Idea\n', updatedAt: '2026-03-04T10:00:00Z', updatedBy: 'Ada' });

describe('ladderFaults', () => {
  it('gives each fault of a 400 its own line', () => {
    const err = new HttpError('PUT failed: 400', 400, { faults: ['level 3 names no files', 'level 9 repeats level 8'] });
    expect(ladderFaults(err)).toEqual(['level 3 names no files', 'level 9 repeats level 8']);
  });

  it('reads a plain string body as the one line', () => {
    expect(ladderFaults(new HttpError('line 4: bad indent', 400, 'line 4: bad indent'))).toEqual(['line 4: bad indent']);
  });

  it('falls back on the message where the body says nothing usable', () => {
    expect(ladderFaults(new HttpError('PUT failed: 400', 400, { faults: [] }))).toEqual(['PUT failed: 400']);
    expect(ladderFaults(new Error('offline'))).toEqual(['offline']);
  });
});

describe('isStale', () => {
  it('is true for a 409 and nothing else', () => {
    expect(isStale(new HttpError('x', 409, 'stale'))).toBe(true);
    expect(isStale(new HttpError('x', 400, 'bad'))).toBe(false);
    expect(isStale(new Error('x'))).toBe(false);
  });
});

describe('ladderStamp', () => {
  it('says the version and who changed it', () => {
    const stamp = ladderStamp(written);
    expect(stamp).toMatch(/^Version 3, last changed by Ada on .+\.$/);
  });

  it('says there is none, and the house scale reads', () => {
    expect(ladderStamp(ladder())).toBe('This project has no ladder. It reads the house scale.');
  });

  it('says there is none after a clear, though the version rose', () => {
    expect(ladderStamp(ladder({ version: 4, updatedBy: 'Ada', updatedAt: '2026-03-05T10:00:00Z' }))).toContain('no ladder');
  });
});

describe('ladderDirty and ladderClears', () => {
  it('is clean where the box holds what was read, whitespace aside', () => {
    expect(ladderDirty(written.yaml, written)).toBe(false);
    expect(ladderDirty(`${written.yaml}\n\n`, written)).toBe(false);
    expect(ladderDirty('levels: {}', written)).toBe(true);
  });

  it('clears only an emptied box over a ladder that exists', () => {
    expect(ladderClears('  \n', written)).toBe(true);
    expect(ladderClears('', ladder())).toBe(false);
    expect(ladderClears('levels: {}', written)).toBe(false);
  });

  it('counts a cleared ladder as none', () => {
    expect(hasLadder(ladder({ version: 4 }))).toBe(false);
    expect(hasLadder(written)).toBe(true);
  });
});
