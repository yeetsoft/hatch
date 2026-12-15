import { describe, expect, it } from 'vitest';
import {
  activeOf,
  canRecord,
  countLabel,
  countOf,
  EVIDENCE_MAX,
  isStale,
  NAME_MAX,
  retiredOf,
  STALE_DAYS,
  SUMMARY_MAX,
  WHERE_MAX,
} from './knownFailures';
import type { KnownFailure, KnownFailureInput } from '../types';

const NOW = new Date('2026-12-14T12:00:00Z');
const daysBefore = (days: number) => new Date(NOW.getTime() - days * 86_400_000).toISOString();

const failure = (over: Partial<KnownFailure> = {}): KnownFailure => ({
  id: 1,
  name: 'Suite.Slow',
  summary: 'Times out on a cold cache.',
  where: null,
  evidence: 'Run 12',
  confirmedBy: 'Ada',
  confirmedAt: daysBefore(1),
  retiredBy: null,
  retiredAt: null,
  retiredNote: null,
  ...over,
});

const input = (over: Partial<KnownFailureInput> = {}): KnownFailureInput => ({
  name: 'Suite.Slow',
  summary: 'Times out.',
  where: null,
  evidence: 'Run 12',
  ...over,
});

describe('isStale', () => {
  it('is 90 days', () => expect(STALE_DAYS).toBe(90));

  it('marks a record at 90 days and not at 89', () => {
    expect(isStale(failure({ confirmedAt: daysBefore(89) }), NOW)).toBe(false);
    expect(isStale(failure({ confirmedAt: daysBefore(90) }), NOW)).toBe(true);
    expect(isStale(failure({ confirmedAt: daysBefore(400) }), NOW)).toBe(true);
  });

  it('never marks a retired record', () => {
    expect(isStale(failure({ confirmedAt: daysBefore(400), retiredAt: daysBefore(1) }), NOW)).toBe(false);
  });

  it('does not mark a date that does not parse', () => {
    expect(isStale(failure({ confirmedAt: 'not a date' }), NOW)).toBe(false);
  });
});

describe('active and retired', () => {
  it('splits on the retired date', () => {
    const a = failure({ id: 1 });
    const b = failure({ id: 2, retiredAt: daysBefore(2) });

    expect(activeOf([a, b])).toEqual([a]);
    expect(retiredOf([a, b])).toEqual([b]);
  });
});

describe('canRecord', () => {
  it('takes a record with the three required fields', () => {
    expect(canRecord(input())).toBe(true);
    expect(canRecord(input({ where: 'Hatch.Api.Tests' }))).toBe(true);
  });

  it('wants a name, a summary and evidence, not blanks', () => {
    expect(canRecord(input({ name: '  ' }))).toBe(false);
    expect(canRecord(input({ summary: '' }))).toBe(false);
    expect(canRecord(input({ evidence: ' \t' }))).toBe(false);
  });

  it('keeps a name on one line', () => {
    expect(canRecord(input({ name: 'a\nb' }))).toBe(false);
  });

  it('holds each field to its bound, measured after trimming', () => {
    expect(canRecord(input({ name: 'n'.repeat(NAME_MAX) }))).toBe(true);
    expect(canRecord(input({ name: 'n'.repeat(NAME_MAX + 1) }))).toBe(false);
    expect(canRecord(input({ name: ` ${'n'.repeat(NAME_MAX)} ` }))).toBe(true);
    expect(canRecord(input({ summary: 's'.repeat(SUMMARY_MAX) }))).toBe(true);
    expect(canRecord(input({ summary: 's'.repeat(SUMMARY_MAX + 1) }))).toBe(false);
    expect(canRecord(input({ evidence: 'e'.repeat(EVIDENCE_MAX) }))).toBe(true);
    expect(canRecord(input({ evidence: 'e'.repeat(EVIDENCE_MAX + 1) }))).toBe(false);
    expect(canRecord(input({ where: 'w'.repeat(WHERE_MAX) }))).toBe(true);
    expect(canRecord(input({ where: 'w'.repeat(WHERE_MAX + 1) }))).toBe(false);
  });
});

describe('labels', () => {
  it('says the count, or a dash where there is none to say', () => {
    expect(countLabel(0)).toBe('0');
    expect(countLabel(3)).toBe('3');
    expect(countLabel(null)).toBe('—');
  });

  it('counts the trimmed length against the bound', () => {
    expect(countOf('  abc ', 300)).toBe('3 of 300');
  });
});
