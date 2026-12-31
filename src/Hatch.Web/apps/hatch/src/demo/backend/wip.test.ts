import { describe, expect, it } from 'vitest';
import { wipSection } from '../sample/project';
import { createDemoState } from './state';
import { wipOf } from './wip';

const state = createDemoState(new Date('2031-03-14T09:30:00Z'));

describe('wipOf', () => {
  it('answers a load and a limit on each slice, with the human-work issues parked aside', () => {
    const wip = wipOf(state);
    expect(wip.statusIds).toEqual(wipSection.statusIds);
    const [stories, epics] = wip.slices;
    expect(stories).toMatchObject({ types: ['story', 'bug'], limit: 4, load: 1, claimedInbound: 0, parked: 2 });
    expect(epics).toMatchObject({ types: ['epic'], limit: 2, load: 1, claimedInbound: 0, parked: 1 });
    expect(stories.parkedIssues).toEqual([
      { key: 'CAFE-13', title: 'See new orders as they arrive', why: 'it is human work' },
      { key: 'CAFE-16', title: 'Mark an order ready', why: 'it is human work' },
    ]);
    expect(epics.parkedIssues).toEqual([{ key: 'CAFE-12', title: 'Barista screen', why: 'it is human work' }]);
  });

  it('counts a work ticket with children as an epic', () => {
    const retyped = {
      ...state,
      issues: state.issues.map((issue) => (issue.type === 'epic' ? { ...issue, type: 'work' as const } : issue)),
    };
    expect(wipOf(retyped).slices.map((slice) => [slice.load, slice.parked])).toEqual(
      wipOf(state).slices.map((slice) => [slice.load, slice.parked]),
    );
  });

  it('reads the limits off the section', () => {
    expect(wipOf(state).slices.map((slice) => slice.limit)).toEqual(wipSection.slices.map((slice) => slice.limit));
  });

  it('parks a local story with the same reason as a human one', () => {
    const local = {
      ...state,
      issues: state.issues.map((issue) => (issue.key === 'CAFE-13' ? { ...issue, humanWork: 'local' as const } : issue)),
    };
    expect(wipOf(local).slices[0].parkedIssues).toEqual([
      { key: 'CAFE-13', title: 'See new orders as they arrive', why: 'it is human work' },
      { key: 'CAFE-16', title: 'Mark an order ready', why: 'it is human work' },
    ]);
  });

  it('gives a slot back and stops listing an issue that is no longer human work', () => {
    const open = {
      ...state,
      issues: state.issues.map((issue) => (issue.key === 'CAFE-13' ? { ...issue, humanWork: 'inherit' as const } : issue)),
    };
    const [stories] = wipOf(open).slices;
    expect(stories.load).toBe(2);
    expect(stories.parked).toBe(1);
    expect(stories.parkedIssues.map((parked) => parked.key)).toEqual(['CAFE-16']);
  });
});
