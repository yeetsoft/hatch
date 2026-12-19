import { describe, expect, it } from 'vitest';
import type { ConversationEvent, ConversationEventKind, ConversationReceipt } from '../types';
import {
  conversationTitle,
  durationPhrase,
  latestOffer,
  marksOf,
  ranPhrase,
  runnerGlyphOf,
  touched,
  turnsOf,
  workingLine,
} from './conversationLines';

let nextId = 0;
const line = (turnId: string, kind: ConversationEventKind, body: string, second = 0): ConversationEvent => ({
  id: ++nextId,
  turnId,
  kind,
  body,
  at: new Date(Date.UTC(2026, 0, 1, 12, 0, second)).toISOString(),
});

describe('turnsOf', () => {
  it('groups lines by turn, with the text, the activities and the answer', () => {
    const turns = turnsOf(
      [
        line('a', 'user', 'Why?'),
        line('a', 'activity', 'Reading the board', 2),
        line('a', 'text', 'Beca', 3),
        line('a', 'text', 'use.', 4),
        line('b', 'user', 'And?', 10),
      ],
      'queued',
    );

    expect(turns.map((t) => [t.text, t.answer, t.end])).toEqual([
      ['Why?', 'Because.', 'done'],
      ['And?', '', 'open'],
    ]);
    expect(turns[0].activities.map((a) => a.body)).toEqual(['Reading the board']);
  });

  it('breaks the answer where an activity came between two fragments, and only there', () => {
    const [turn] = turnsOf(
      [
        line('a', 'activity', 'first'),
        line('a', 'text', 'Looking.'),
        line('a', 'activity', 'second'),
        line('a', 'activity', 'third'),
        line('a', 'text', 'Found'),
        line('a', 'text', ' it.'),
      ],
      'idle',
    );

    expect(turn.answer).toBe('Looking.\n\nFound it.');
  });

  it('reads a turn with no closing line as done once the conversation is idle', () => {
    expect(turnsOf([line('a', 'user', 'Hi'), line('a', 'text', 'Hello')], 'idle')[0].end).toBe('done');
    expect(turnsOf([line('a', 'user', 'Hi'), line('a', 'text', 'Hello')], 'running')[0].end).toBe('open');
  });

  it('reads a cut-off turn as failed, and marks it apart from one that went wrong', () => {
    const turns = turnsOf(
      [
        line('a', 'user', 'Hi'),
        line('a', 'text', 'Half'),
        line('a', 'cut', 'the runner stopped answering'),
        line('b', 'user', 'Again'),
        line('b', 'error', 'it broke'),
      ],
      'idle',
    );

    expect(turns.map((t) => [t.end, t.cut, t.error])).toEqual([
      ['failed', true, 'the runner stopped answering'],
      ['failed', false, 'it broke'],
    ]);
  });

  it('reads stopped and failed off their own lines, whatever the state says', () => {
    const stopped = turnsOf([line('a', 'user', 'Hi'), line('a', 'text', 'Half'), line('a', 'stopped', 'stopped')], 'running');
    expect(stopped[0].end).toBe('stopped');
    expect(stopped[0].answer).toBe('Half');

    const failed = turnsOf([line('a', 'user', 'Hi'), line('a', 'error', 'it broke\n  at Thing()')], 'idle');
    expect(failed[0].end).toBe('failed');
    expect(failed[0].error).toBe('it broke');
  });
});

describe('the lines of a turn', () => {
  it('folds what it ran into a count and a time', () => {
    const [turn] = turnsOf(
      [line('a', 'user', 'Go'), line('a', 'activity', 'one', 1), line('a', 'activity', 'two', 2), line('a', 'text', 'ok', 9)],
      'idle',
    );
    expect(ranPhrase(turn)).toBe('ran 2 commands · 9 s');
    expect(ranPhrase(turnsOf([line('b', 'user', 'Go')], 'idle')[0])).toBeNull();
  });

  it('says the newest activity, or what it waits on, and for how long', () => {
    const now = new Date(Date.UTC(2026, 0, 1, 12, 1, 5));
    const [queued] = turnsOf([line('a', 'user', 'Go')], 'queued');
    expect(workingLine(queued, 'queued', 'Nimbus', now)).toEqual({ what: 'waiting for Nimbus', took: '1 min 5 s' });
    expect(workingLine(queued, 'running', 'Nimbus', now).what).toBe('working');

    const [busy] = turnsOf([line('b', 'user', 'Go'), line('b', 'activity', 'Reading a', 1), line('b', 'activity', 'Reading b', 2)], 'running');
    expect(workingLine(busy, 'running', 'Nimbus', now).what).toBe('Reading b');
  });

  it('phrases durations', () => {
    expect(durationPhrase(-5000)).toBe('0 s');
    expect(durationPhrase(59_400)).toBe('59 s');
    expect(durationPhrase(180_000)).toBe('3 min');
    expect(durationPhrase(192_000)).toBe('3 min 12 s');
  });

  it('names an untitled conversation and draws an off runner as gone', () => {
    expect(conversationTitle('')).toBe('New conversation');
    expect(conversationTitle('Why')).toBe('Why');
    expect(runnerGlyphOf('off')).toBe('gone');
    expect(runnerGlyphOf('working')).toBe('working');
  });
});

let nextReceipt = 0;
const receipt = (turnId: string | null, issueKey: string, verb = 'Commented on'): ConversationReceipt => ({
  id: ++nextReceipt,
  turnId,
  verb,
  issueKey,
  type: 'task',
  title: `Title of ${issueKey}`,
  at: '2026-01-01T12:00:00.000Z',
});

describe('receipts in their turn', () => {
  const events = [line('a', 'user', 'One'), line('a', 'text', 'Done.', 1), line('b', 'user', 'Two', 10), line('b', 'text', 'Done.', 11)];

  it('puts each receipt in the turn it names, in the order given', () => {
    const turns = turnsOf(events, 'idle', [receipt('a', 'HA-1', 'Filed'), receipt('b', 'HA-2'), receipt('a', 'HA-3', 'Moved')]);

    expect(turns.map((t) => t.receipts.map((r) => r.issueKey))).toEqual([['HA-1', 'HA-3'], ['HA-2']]);
  });

  it('puts a receipt with no turn at the end, on the last one', () => {
    const turns = turnsOf(events, 'idle', [receipt(null, 'HA-9'), receipt('no-such-turn', 'HA-8')]);

    expect(turns[0].receipts).toEqual([]);
    expect(turns[1].receipts.map((r) => r.issueKey)).toEqual(['HA-9', 'HA-8']);
  });

  it('draws none where there are none, and none where there is no turn', () => {
    expect(turnsOf(events, 'idle').every((t) => t.receipts.length === 0)).toBe(true);
    expect(turnsOf([], 'idle', [receipt(null, 'HA-9')])).toEqual([]);
  });
});

describe('touched', () => {
  it('lists each ticket once, with its latest verb, newest first', () => {
    const list = touched([
      receipt('a', 'HA-1', 'Filed'),
      receipt('a', 'HA-2', 'Filed'),
      receipt('a', 'HA-1', 'Commented on'),
      receipt('a', 'HA-3', 'Moved'),
      receipt('a', 'HA-2', 'Moved'),
    ]);

    expect(list.map((t) => [t.issueKey, t.verb])).toEqual([
      ['HA-2', 'Moved'],
      ['HA-3', 'Moved'],
      ['HA-1', 'Commented on'],
    ]);
  });

  it('is empty for no receipts', () => {
    expect(touched([])).toEqual([]);
  });
});

describe('the takeover’s lines', () => {
  const NONE = '00000000-0000-0000-0000-000000000000';

  it('are no turn and no part of one', () => {
    const events = [
      line('a', 'user', 'Fix it'),
      line('a', 'offer', 'Take over?'),
      line(NONE, 'takeover', 'Took over'),
      line('a', 'text', 'Done.'),
      line(NONE, 'returned', 'Given back.'),
    ];
    const turns = turnsOf(events, 'idle');

    expect(turns).toHaveLength(1);
    expect(turns[0].firstId).toBe(events[0].id);
    expect(turns[0].answer).toBe('Done.');
    expect(turns[0].lastAt).toBe(events[3].at);
  });

  it('mark where the machine was taken and given back, with what was set aside', () => {
    const marks = marksOf([
      line(NONE, 'takeover', 'Took over after DEMO-18 finished · asked by you'),
      line('a', 'user', 'Hi'),
      line(NONE, 'returned', 'Given back.\n- cafe: stashed on demo-34\n\nsite: clean'),
      line(NONE, 'returned', 'Given back.'),
    ]);

    expect(marks.map((m) => [m.kind, m.summary, m.details])).toEqual([
      ['takeover', 'Took over after DEMO-18 finished · asked by you', []],
      ['returned', 'Given back.', ['cafe: stashed on demo-34', 'site: clean']],
      ['returned', 'Given back.', []],
    ]);
  });

  it('keep the newest offer until the machine is taken or given back', () => {
    const first = line('a', 'offer', 'one');
    const second = line('b', 'offer', 'two');
    expect(latestOffer([first, second])).toBe(second);
    expect(latestOffer([first, line(NONE, 'takeover', 'Took over')])).toBeNull();
    expect(latestOffer([first, line(NONE, 'returned', 'Given back.')])).toBeNull();
    expect(latestOffer([])).toBeNull();
  });
});
