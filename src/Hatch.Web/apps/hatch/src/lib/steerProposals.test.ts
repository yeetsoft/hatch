import { describe, expect, it } from 'vitest';
import {
  isProposalsView,
  openPitchId,
  othersOf,
  othersWords,
  paneShown,
  pitchesRedirect,
  proposalsHead,
  proposalsPressWords,
  refusedBatch,
  refusedWords,
  withPane,
  withPitch,
  withoutProposalKeys,
} from './steerProposals';
import { PLAIN_VIEW } from './steerView';
import type { ReadinessAreaRow } from '../types';

const q = (search: string) => new URLSearchParams(search);

const row = (id: number, name = `Pitch ${id}`): ReadinessAreaRow => ({ kind: 'proposal', id, projectKey: 'PRJ', name });

describe('the address', () => {
  it('is the Proposals view where it narrows to proposals', () => {
    expect(isProposalsView({ ...PLAIN_VIEW, filters: ['has-proposal'] })).toBe(true);
    expect(isProposalsView({ ...PLAIN_VIEW, filters: ['climbing'] })).toBe(false);
  });

  it('holds a pitch open only for a whole number above nothing', () => {
    expect(openPitchId(q('pitch=9'))).toBe(9);
    for (const search of ['', 'pitch=', 'pitch=0', 'pitch=-1', 'pitch=1.5', 'pitch=x']) expect(openPitchId(q(search))).toBeNull();
  });

  it('shows a desk the rows or the decided list, and a phone the cards until it asks for the list', () => {
    expect(paneShown(q(''), false)).toBe('rows');
    expect(paneShown(q('list=1'), false)).toBe('rows');
    expect(paneShown(q('decided=1'), false)).toBe('decided');
    expect(paneShown(q(''), true)).toBe('one');
    expect(paneShown(q('list=1'), true)).toBe('rows');
    expect(paneShown(q('decided=1&list=1'), true)).toBe('decided');
  });

  it('writes a pane, closing the open pitch and keeping the rest', () => {
    const here = q('filter=has-proposal&from=own&pitch=3&list=1');
    expect(withPane(here, 'decided', true).toString()).toBe('filter=has-proposal&from=own&decided=1');
    expect(withPane(here, 'rows', true).toString()).toBe('filter=has-proposal&from=own&list=1');
    expect(withPane(here, 'rows', false).toString()).toBe('filter=has-proposal&from=own');
    expect(withPane(here, 'one', true).toString()).toBe('filter=has-proposal&from=own');
  });

  it('opens and closes a pitch', () => {
    expect(withPitch(q('list=1'), 4).toString()).toBe('list=1&pitch=4');
    expect(withPitch(q('list=1&pitch=4'), null).toString()).toBe('list=1');
  });

  it('drops the pitch, the decided list and the phone list, and nothing else', () => {
    expect(withoutProposalKeys(q('scope=AER&filter=climbing&from=own&pitch=1&decided=1&list=1')).toString()).toBe(
      'scope=AER&filter=climbing&from=own',
    );
  });
});

describe('pitchesRedirect', () => {
  it('keeps the scope, the queue and the pitch, and narrows to proposals', () => {
    expect(pitchesRedirect('')).toBe('?filter=has-proposal');
    expect(pitchesRedirect('?pitch=7')).toBe('?filter=has-proposal&pitch=7');
    expect(pitchesRedirect('?scope=AER,HA&from=sentinel')).toBe('?scope=AER,HA&filter=has-proposal&from=sentinel');
  });

  it('turns view=decided into decided=1 and drops every other view', () => {
    expect(pitchesRedirect('?view=decided')).toBe('?filter=has-proposal&decided=1');
    expect(pitchesRedirect('?view=one')).toBe('?filter=has-proposal');
  });
});

describe('the words', () => {
  it('counts the waiting over the rows and on the press', () => {
    expect(proposalsHead(3)).toBe('Proposals \u00b7 3 waiting');
    expect(proposalsHead(0)).toBe('Proposals \u00b7 0 waiting');
    expect(proposalsPressWords(1)).toBe('1 proposal waiting');
    expect(proposalsPressWords(1200)).toBe('1,200 proposals waiting');
    expect(othersWords(2)).toBe('Decide the other 2');
  });
});

describe('a refused batch', () => {
  const sent = [row(1), row(2, 'Retry billing errors'), row(3)];

  it('names the proposal the server counted to, and says why', () => {
    const batch = refusedBatch("verdict 2: AER's ladder has no level: mark one first", sent, 'yes_design');

    expect(batch?.refused).toBe(sent[1]);
    expect(batch?.call).toBe('yes_design');
    expect(refusedWords(batch!)).toBe(
      "Nothing was written. \u201cRetry billing errors\u201d: AER's ladder has no level: mark one first",
    );
  });

  it('is nothing for a failure that names no verdict, or one past what was sent', () => {
    expect(refusedBatch('POST failed: 500', sent, 'no')).toBeNull();
    expect(refusedBatch('verdict 4: there is no pitch 9', sent, 'no')).toBeNull();
    expect(refusedBatch(null, sent, 'no')).toBeNull();
  });

  it('leaves the others to decide: all but the refused, still ticked', () => {
    const batch = refusedBatch('verdict 2: no', sent, 'yes')!;

    expect(othersOf(batch, new Set(['proposal:1', 'proposal:2', 'proposal:3']))).toEqual([sent[0], sent[2]]);
    expect(othersOf(batch, new Set(['proposal:2', 'proposal:3']))).toEqual([sent[2]]);
    expect(othersOf(batch, new Set(['proposal:2']))).toEqual([]);
  });
});
