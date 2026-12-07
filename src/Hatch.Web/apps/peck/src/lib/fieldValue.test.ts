import { describe, expect, it } from 'vitest';
import type { ClashField } from '../keep/changes';
import { drawField } from './fieldValue';
import { formatDate } from './formatDate';

describe('formatDate', () => {
  it('is day, short month, year', () => {
    expect(formatDate('2026-12-05T12:00:00Z', 'UTC')).toBe('5 Dec 2026');
    expect(formatDate('2026-03-01T12:00:00Z', 'UTC')).toBe('1 Mar 2026');
  });

  it('reads a date and time in the zone it is given', () => {
    expect(formatDate('2026-12-05T20:00:00Z', 'Pacific/Auckland')).toBe('6 Dec 2026');
  });

  it('keeps a date alone on its own day wherever the phone is', () => {
    expect(formatDate('2026-12-05', 'America/Los_Angeles')).toBe('5 Dec 2026');
  });

  it('gives back text that is not a date', () => {
    expect(formatDate('soon')).toBe('soon');
  });
});

describe('drawField', () => {
  it.each([
    ['title', '  Buy milk ', 'Buy milk'],
    ['description', 'Notes\nmore', 'Notes\nmore'],
    ['specification', ' Do it ', 'Do it'],
    ['dueAt', '2026-12-24', '24 Dec 2026'],
    ['askedBy', { name: ' Theo ', personId: null }, 'Theo'],
    ['source', { kind: 'meeting', quote: ' We said so ', link: null }, 'We said so'],
    ['source', { kind: 'email', quote: null, link: null }, 'email'],
    ['source', { kind: 'meeting', quote: null, link: null, name: ' Fernhill weekly ' }, 'Fernhill weekly'],
    ['source', { kind: 'slack', quote: ' Can you? ', link: null, name: ' #support ' }, '#support: Can you?'],
    ['leftOutOfReport', true, 'Left out'],
    ['leftOutOfReport', false, 'Included'],
    ['state', 'open', 'Open'],
    ['state', 'done', 'Done'],
    ['state', 'dropped', 'Dropped'],
    ['assignee', { to: { kind: 'person', id: 'p2', name: ' Theo ' } }, 'To Theo'],
    ['assignee', { to: { kind: 'person', id: 'p2', name: 'Theo' }, note: ' over to you ' }, 'To Theo\n"over to you"'],
    ['assignee', { to: { kind: 'person', id: 'p2', name: 'Theo' }, note: '   ' }, 'To Theo'],
    ['assignee', { kind: 'person', id: 'p3', name: ' Ada ' }, 'Ada'],
    ['assignee', null, 'Nobody'],
    ['assignee', { kind: 'person', id: 'p3', name: '' }, 'Nobody'],
  ] as [ClashField, unknown, string][])('draws %s %j as "%s"', (field, value, drawn) => {
    expect(drawField(field, value, 'UTC')).toBe(drawn);
  });

  it.each([
    ['title', null],
    ['title', '   '],
    ['description', ''],
    ['dueAt', null],
    ['dueAt', ''],
    ['askedBy', {}],
    ['askedBy', { name: '  ' }],
    ['source', {}],
    ['source', null],
    ['state', null],
  ] as [ClashField, unknown][])('says empty for %s holding %j', (field, value) => {
    expect(drawField(field, value)).toBe('empty');
  });
});
