import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { TrainsPanel } from './TrainsPanel';
import type { IssueCard, TrainQuestion, TrainRow } from '../types';

/* A pure view of the row it is given: these feed it a row and check it drew that row, in that order. */

const NOW = new Date('2026-12-16T12:00:00Z');
const ago = (seconds: number) => new Date(NOW.getTime() - seconds * 1000).toISOString();

const question = (over: Partial<TrainQuestion> = {}): TrainQuestion => ({
  id: 'pull-request-open',
  ask: 'Its pull request is open',
  status: 'answered',
  answer: 'not closed, not a draft',
  facts: null,
  ...over,
});

const row = (over: Partial<TrainRow> = {}): TrainRow => ({
  place: 2,
  key: 'AER-19',
  title: 'Drain order on shutdown',
  type: 'story',
  priority: 'normal',
  priorityFrom: null,
  tags: [],
  pullRequestUrl: 'https://forge.example/AER-19/pull/1',
  state: 'in-line',
  sentence: 'Waiting its turn behind AER-12, position 2 in the train.',
  next: [{ kind: 'turn', words: '' }],
  why: {
    position: 2,
    priority: 'normal',
    priorityFrom: null,
    fixesTrunk: false,
    sentence: 'AER-12 is ahead of it because AER-12 is expedited. Nothing else is.',
    facts: [
      { name: 'Priority', says: 'normal, its own', effect: 'after expedited' },
      { name: 'Fixes a failing trunk', says: 'no, and main is passing', effect: 'no effect' },
      { name: 'Rank in Approved', says: '1st of the normal tickets', effect: 'ahead of AER-21' },
    ],
  },
  steps: [
    { actor: { kind: 'forge', words: 'the forge' }, words: "AER-12's build finishes." },
    { actor: { kind: 'driver', words: 'Jeff' }, words: 'Jeff merges AER-12.' },
  ],
  questions: [question()],
  events: [{ kind: 'moved', actor: 'the board', at: ago(720), sentence: 'Moved to Approved by the board.' }],
  ...over,
});

const card = (key: string): IssueCard =>
  ({
    key,
    projectKey: key.split('-')[0],
    type: 'story',
    title: `Title of ${key}`,
    statusId: 1,
    rank: 0,
    parentKey: null,
    readyAt: null,
    dueAt: null,
    openQuestions: 0,
    assignee: null,
  }) as IssueCard;

const DEFAULT_CARD = card('AER-19');

function draw(over: Partial<TrainRow> = {}, holder: IssueCard | null = DEFAULT_CARD) {
  const drawn = row(over);
  return renderToStaticMarkup(
    <MemoryRouter>
      <TrainsPanel row={drawn} now={NOW} card={holder ?? undefined} onShow={() => {}} onClose={() => {}} />
    </MemoryRouter>,
  );
}

const decode = (html: string) =>
  html
    .replace(/<[^>]*>/g, '')
    .replace(/&lt;/g, '<')
    .replace(/&gt;/g, '>')
    .replace(/&quot;/g, '"')
    .replace(/&#x27;/g, "'")
    .replace(/&amp;/g, '&');

describe('TrainsPanel', () => {
  it('draws nothing for a row with no why', () => {
    expect(draw({ why: null })).toBe('');
  });

  it("heads the why section with its ordinal position, and draws its three facts with their badge and the sentence", () => {
    const html = draw();
    expect(html).toContain('Why it is 2nd');
    expect(html).toContain('Priority');
    expect(html).toContain('normal, its own');
    expect(html).toContain('after expedited');
    expect(html).toContain('AER-12 is ahead of it because AER-12 is expedited. Nothing else is.');
  });

  it('draws the why sentence character for character', () => {
    const sentence = 'Waits for <b>"Jeff"</b> &  two  spaces\'s end';
    const html = draw({ why: { position: 1, priority: 'normal', priorityFrom: null, fixesTrunk: false, sentence, facts: null } });
    expect(decode(html)).toContain(sentence);
  });

  it('numbers each step, with its mover and words', () => {
    const html = draw();
    expect(html).toContain('What happens next');
    expect(html).toContain('the forge');
    expect(decode(html)).toContain("AER-12's build finishes.");
    expect(html).toContain('Jeff');
    expect(html).toContain('Jeff merges AER-12.');
  });

  it("draws the row's events with how long ago", () => {
    const html = draw();
    expect(html).toContain('On this ticket');
    expect(html).toContain('Moved to Approved by the board.');
    expect(html).toContain('12 minutes ago');
  });

  it('marks exactly one of the thirteen questions as deciding, wherever it falls', () => {
    const ids = Array.from({ length: 13 }, (_, i) => `q${i}`);
    for (let decided = 0; decided < ids.length; decided++) {
      const questions = ids.map((id, i) =>
        question({
          id,
          status: i < decided ? 'answered' : i === decided ? 'decided' : 'not-reached',
          answer: i < decided ? 'Passed.' : i === decided ? 'This is where it stands.' : 'Not asked: an earlier question decided the row.',
        }),
      );
      const html = draw({ questions });
      expect((html.match(/Where it stands/g) ?? []).length).toBe(1);
    }
  });

  it('greys a question never reached, showing only its ask', () => {
    const html = draw({ questions: [question({ status: 'not-reached', answer: 'Not asked: an earlier question decided the row.' })] });
    expect(html).toContain('hatch-trains-q--not-reached');
    expect(html).not.toContain('Not asked');
  });

  it('carries an answered question\'s facts: commit, branch, runner, age and the trunk', () => {
    const html = draw({
      questions: [
        question({
          facts: { commit: 'b7e4a90aa11', branch: 'aer-19-drain-order-on-shutdown', runner: 'Annie', at: ago(180), trunk: 'main', trunkCommit: '3f9d2c1aa11', trunkMoved: false },
        }),
      ],
    });
    expect(html).toContain('b7e4a90');
    expect(html).toContain('aer-19-drain-order-on-shutdown');
    expect(html).toContain('Annie');
    expect(html).toContain('3 minutes ago');
    expect(html).toContain('main');
    expect(html).toContain('3f9d2c1');
    expect(html).not.toContain('has moved since');
  });

  it('notes beside a check that its trunk has moved, only where the check says so', () => {
    const facts = { commit: 'abc', branch: 'b', runner: 'r', at: ago(60), trunk: 'main', trunkCommit: 'def4567', trunkMoved: true };
    expect(draw({ questions: [question({ facts })] })).toContain('main has moved since');
    expect(draw({ questions: [question({ facts: { ...facts, trunkMoved: false } })] })).not.toContain('has moved since');
    expect(draw({ questions: [question({ facts: { ...facts, trunkMoved: null } })] })).not.toContain('has moved since');
  });

  it('links the ticket and its pull request, and the foot names hatch queue', () => {
    const html = draw();
    expect(html).toContain('href="/issues/AER-19"');
    expect(html).toContain('Open AER-19');
    expect(html).toContain('href="https://forge.example/AER-19/pull/1"');
    expect(html).toContain('hatch queue');
  });

  it('leaves out the pull request link where the row has none', () => {
    expect(draw({ pullRequestUrl: null })).not.toContain('href="https://forge.example');
  });

  it('disables Show it on the board where the page holds no card for the row', () => {
    expect(draw({}, null)).toContain('disabled');
    expect(draw({})).not.toContain('disabled');
  });
});
