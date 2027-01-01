import { afterEach, describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { BallotCards } from './BallotCards';
import { questionEmptyWords } from '../lib/attention';
import { LEVEL_WORDS } from '../lib/questions';
import { timeOfDay } from '../lib/ballotCards';
import type { BallotNode, BallotQuestion, Question } from '../types';

/* No DOM here, so this is structural - react-dom/server, as BallotTree.test.tsx
   reads. */

vi.mock('../lib/markdown', () => ({ renderMarkdown: (source: string) => source }));
vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

const noop = () => undefined;

afterEach(() => vi.unstubAllGlobals());

const question = (over: Partial<Question>): Question => ({
  id: 1,
  issueKey: 'PRJ-2',
  issueTitle: 'A story',
  body: 'Which of the two should it be?',
  askedBy: 'a-runner',
  askedAt: '2026-01-10T09:00:00Z',
  options: null,
  answers: [],
  level: 'hold',
  lookBack: false,
  ...over,
});

const ask = (q: Partial<Question>, holds: number): BallotQuestion => ({
  question: question(q),
  holds,
  pictures: [],
  wentAheadOn: null,
  issueStatus: null,
  closedAt: null,
  merged: null,
  landings: null,
  split: null,
});

const roots: BallotNode[] = [
  {
    key: 'PRJ-1',
    projectKey: 'PRJ',
    type: 'epic',
    title: 'The epic',
    excerpt: '',
    isTerminal: false,
    children: [
      { key: 'PRJ-2', projectKey: 'PRJ', type: 'story', title: 'A story', excerpt: '', isTerminal: false, children: [], questions: [], pictures: [] },
    ],
    questions: [],
    pictures: [],
  },
];

const options = [
  { label: 'Keep it', detail: null, recommended: false },
  { label: 'Change it', detail: 'Costs a day.', recommended: true },
];

const lookBackItem: BallotQuestion = {
  ...ask({ id: 3, level: 'merge', lookBack: true, options }, 0),
  wentAheadOn: 'Change it',
  issueStatus: 'Done',
  closedAt: '2026-02-03T10:00:00Z',
  merged: true,
};

const three = [
  ask({ id: 1, level: 'hold', options }, 3),
  ask({ id: 2, level: 'build', issueKey: 'PRJ-3', issueTitle: 'A task' }, 1),
  lookBackItem,
];

const render = (questions: BallotQuestion[]) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <BallotCards questions={questions} roots={roots} onAnswered={noop} onClose={noop} onList={noop} onNotNow={noop} />
    </MemoryRouter>,
  );

describe('BallotCards', () => {
  it('draws the first question with its place in the ballot', () => {
    const html = render(three);

    expect(html).toContain('Ballot');
    expect(html).toContain('1 of 3, most blocking first');
    expect(html).toContain('Close');
    expect(html).toContain('Which of the two should it be?');
  });

  it('draws the chain: the root, then the issue linked with its key and title', () => {
    const html = render(three);

    expect(html).toContain('The epic');
    expect(html).toMatch(/<a [^>]*href="\/issues\/PRJ-2"[^>]*>.*PRJ-2.*A story/);
  });

  it('draws what it holds and its level as two pills', () => {
    const html = render(three);

    expect(html).toContain('Holds 3 issues');
    expect(html).toContain(LEVEL_WORDS.hold);
  });

  it('says issue, not issues, for one', () => {
    const second = render([three[1], three[0]]);
    expect(second).toContain('Holds 1 issue<');
    expect(second).toContain(LEVEL_WORDS.build);
  });

  it('draws a look-back question as what was decided, what happened since, and two presses', () => {
    const html = render([lookBackItem]);

    expect(html).toContain('Decided without you');
    expect(html).toContain('Change it');
    expect(html).toContain('It stands in Done');
    expect(html).toContain('its pull request merged');
    expect(html).toContain('>Keep<');
    expect(html).toContain('>Overturn<');
    expect(html).toContain('Holds nothing');
    expect(html).not.toContain('Say something else');
    expect(html).not.toContain('aria-label="Set level"');
  });

  it('draws a program look-back as answered by a session, with the key, the decision, and what it found', () => {
    const withAnswer: BallotQuestion = {
      ...lookBackItem,
      wentAheadOn: 'Change it.',
      question: question({
        id: 3,
        level: 'merge',
        lookBack: true,
        options,
        answers: [
          {
            id: 10,
            author: 'hatch-loop',
            body: 'Change it.\n\nIt cost less than keeping it.',
            kind: 'answer',
            answersId: 3,
            options: null,
            createdAt: '2026-02-03T09:00:00Z',
            deliveredAt: null,
            deliveredTo: null,
            level: null,
            answeredAfter: false,
            authorKind: 'key',
          },
        ],
      }),
    };
    const html = render([withAnswer]);

    expect(html).toContain('Answered by a session');
    expect(html).toContain('hatch-loop');
    expect(html).toContain('Change it.');
    expect(html).toContain('Found in');
    expect(html).toContain('It cost less than keeping it.');
    expect(html).not.toContain('Decided without you');
    expect(html).toContain('>Keep<');
    expect(html).toContain('>Overturn<');
  });

  it('says its work landed on the trunk where the pull request did not merge', () => {
    const html = render([{ ...lookBackItem, merged: false, landings: [{ canonical: 'a/b', sha: 'abc' }] }]);

    expect(html).toContain('its work landed on the trunk');
    expect(html).not.toContain('its pull request merged');
  });

  it('draws an open question with neither the decided line nor the presses', () => {
    const html = render([three[0]]);

    expect(html).not.toContain('Decided without you');
    expect(html).not.toContain('>Keep<');
    expect(html).not.toContain('>Overturn<');
  });

  it('puts the recommended option first', () => {
    const html = render(three);

    expect(html.indexOf('Change it')).toBeGreaterThan(-1);
    expect(html.indexOf('Change it')).toBeLessThan(html.indexOf('Keep it'));
    expect(html).toContain('recommended');
  });

  it('counts what is behind it: those to answer and those to look over', () => {
    const html = render(three);

    expect(html).toContain('Then 1 more to answer, and 1 decided without you to look over');
    expect(html).toContain('Skip');
  });

  it('disables Skip on the last card', () => {
    const html = render([three[2]]);

    expect(html).toContain('Nothing else is waiting');
    expect(html).toMatch(/<button[^>]*disabled=""[^>]*>Skip</);
  });

  it('offers the other answer and the level buttons, and no principle', () => {
    const html = render(three);

    expect(html).toContain('Say something else');
    expect(html).toContain('aria-label="Set level"');
    expect(html.toLowerCase()).not.toContain('principle');
  });

  describe('the clock', () => {
    const soon = new Date(Date.now() + 40 * 60_000 + 30_000).toISOString();
    const running = { at: soon, option: 'Change it', needsPerson: false, why: null, whyText: null, stoppedAt: null, waitMinutes: null };

    it('says when an open question settles and offers to stop the clock', () => {
      const html = render([ask({ options, undo: 'easy', settle: running }, 1)]);

      expect(html).toContain(`Goes ahead on &quot;Change it&quot; at ${timeOfDay(soon)}, in 40 minutes. Easy to undo.`);
      expect(html).toContain('Stop the clock');
    });

    it('offers no stop where the clock is stopped or never runs, and says why', () => {
      const stopped = render([ask({ settle: { ...running, at: null, option: null, why: 'stopped', stoppedAt: soon } }, 1)]);
      expect(stopped).toContain('The clock is stopped. It waits for you.');
      expect(stopped).not.toContain('Stop the clock');

      const never = render([ask({ settle: { ...running, at: null, option: null, why: 'no-wait', whyText: 'No clock here.' } }, 1)]);
      expect(never).toContain('No clock here.');
      expect(never).not.toContain('Stop the clock');
    });

    it('draws none of it on a question with no forecast', () => {
      const html = render([ask({ options }, 1)]);

      expect(html).not.toContain('hatch-ballot-card-settle');
      expect(html).not.toContain('Stop the clock');
    });

    it('says what the board settled on a look back, and offers no stop', () => {
      const html = render([
        {
          ...lookBackItem,
          question: {
            ...lookBackItem.question,
            undo: 'easy',
            settledAt: '2026-01-10T11:00:00Z',
            settledOn: 'Change it',
            settle: { ...running, at: null, waitMinutes: 60 },
          },
        },
      ]);

      expect(html).toContain(`The board went ahead on &quot;Change it&quot; at ${timeOfDay('2026-01-10T11:00:00Z')}, after the 1-hour wait for easy questions, at merge.`);
      expect(html).not.toContain('Stop the clock');
      expect(html).not.toContain('hatch-ballot-card-settle');
    });

    it('draws no settled sentence on a look back the board did not settle', () => {
      expect(render([lookBackItem])).not.toContain('The board went ahead');
    });
  });

  it('says the ballot is clear, with the switch to the list, once nothing is left', () => {
    const html = render([]);

    expect(html).toContain(questionEmptyWords());
    expect(html).toContain('Show the list by issue');
  });
});

describe('Not now on the card', () => {
  const PRESS = 'aria-label="Not now: set this work aside"';

  it('follows the options', () => {
    const html = render([ask({ options }, 1)]);

    expect(html.indexOf(PRESS)).toBeGreaterThan(html.indexOf('hatch-options'));
    expect(html.indexOf(PRESS)).toBeLessThan(html.indexOf('Say something else'));
  });

  it('is drawn on a question in prose', () => {
    expect(render([ask({}, 1)])).toContain(PRESS);
  });

  it('is not drawn on a look back', () => {
    expect(render([lookBackItem])).not.toContain(PRESS);
  });
});

describe('BallotCards, a day to look again that has come', () => {
  const lookAgain = { key: 'PRJ-9', on: '2026-03-03', parkedSince: '2026-01-22T09:00:00Z', under: 3 };
  const due = (over: Partial<BallotQuestion> = {}): BallotQuestion => ({
    ...ask({ id: 7, level: 'build', options, undo: 'easy', settle: null }, 2),
    lookAgain,
    ...over,
  });
  const drawn = (item: BallotQuestion, onGiveUp?: (key: string) => void): string =>
    renderToStaticMarkup(
      <MemoryRouter>
        <BallotCards
          questions={[item]}
          roots={roots}
          onAnswered={noop}
          onClose={noop}
          onList={noop}
          onNotNow={noop}
          onGiveUp={onGiveUp}
        />
      </MemoryRouter>,
    );

  it('says when and how long, names the parked ticket and what is under it, and offers the three presses', () => {
    vi.useFakeTimers({ now: new Date('2026-03-03T12:00:00Z') });
    const html = drawn(due(), noop);
    vi.useRealTimers();

    expect(html).toContain('You asked to see this again on 3 March. Parked 40 days.');
    expect(html).toContain('href="/issues/PRJ-9"');
    expect(html).toContain('href="/issues/PRJ-9#progress"');
    expect(html).toContain('3 tickets');
    expect(html).toContain('min="2026-03-04"');
    expect(html).toContain('>Later<');
    expect(html).toContain('>Give up<');
    expect(html).toContain('None of these lifts the pause.');
    expect(html).toContain('Change it');
    expect(html).toContain('Say something else');
    expect(html).toContain('>Skip<');
  });

  it('draws no pills, level control, clock stop or Not now', () => {
    const html = drawn(due({ question: question({ id: 7, options, settle: { at: '2030-01-01T00:00:00Z' } as Question['settle'] }) }), noop);

    expect(html).not.toContain('hatch-ballot-card-pill');
    expect(html).not.toContain('Stop the clock');
    expect(html).not.toContain('Not now');
    expect(html).not.toContain('hatch-question-level');
  });

  it('says no ticket, with no link, where nothing is under it, and offers no Give up where nothing can shelve it', () => {
    const html = drawn(due({ lookAgain: { ...lookAgain, under: 0 } }));

    expect(html).toContain('no ticket');
    expect(html).not.toContain('#progress');
    expect(html).not.toContain('Give up');
  });

  it('is one card with both marks and one pause sentence where a session also split it', () => {
    const html = drawn(due({ split: { key: 'PRJ-9', fromKey: 'PRJ-1', by: 'a-session', setAside: 3 } }), noop);

    expect(html).toContain('a-session split ');
    expect(html).toContain('>Leave it parked<');
    expect(html).toContain('>Later<');
    expect(html).toContain('>Give up<');
    expect(html).not.toContain('neither does Leave it parked');
    expect(html.split('lifts the pause').length - 1).toBe(1);
  });
});

describe('BallotCards, a split a session made', () => {
  const split = { key: 'PRJ-9', fromKey: 'PRJ-1', by: 'a-session', setAside: 3 };
  const marked = (over: Partial<BallotQuestion> = {}): BallotQuestion => ({
    ...ask({ id: 7, level: 'build', options, undo: 'easy', settle: null }, 2),
    split,
    ...over,
  });

  it('says who split what, links both tickets and offers the options, the answer and Leave it parked', () => {
    const html = render([marked()]);

    expect(html).toContain('a-session split ');
    expect(html).toContain('href="/issues/PRJ-9"');
    expect(html).toContain('href="/issues/PRJ-1"');
    expect(html).toContain('set 3 tickets aside.');
    expect(html).toContain('Answering does not lift the pause, and neither does Leave it parked.');
    expect(html).toContain('>Leave it parked<');
    expect(html).toContain('Change it');
    expect(html).toContain('Say something else');
  });

  it('offers no Not now, since the ticket is parked already', () => {
    expect(render([marked()])).not.toContain('Not now: set this work aside');
  });

  it('draws no pill, settle line, clock stop or level control', () => {
    const html = render([
      marked({
        question: question({
          id: 7,
          options,
          settle: { at: '2030-01-01T00:00:00Z', option: 'Change it', needsPerson: false, why: null, whyText: null, stoppedAt: null, waitMinutes: null },
        }),
      }),
    ]);

    expect(html).not.toContain('hatch-ballot-card-pill');
    expect(html).not.toContain('hatch-ballot-card-settle');
    expect(html).not.toContain('Stop the clock');
    expect(html).not.toContain('aria-label="Set level"');
  });

  it('names no key for an original the reader cannot see, and says one ticket', () => {
    const html = render([marked({ split: { ...split, fromKey: null, setAside: 1 } })]);

    expect(html).toContain('off another ticket and set 1 ticket aside.');
    expect(html).not.toContain('href="/issues/PRJ-1"');
  });

  it('is drawn as a card, not a look back, where a session answered it, and is counted as one to answer', () => {
    const answered = marked({ question: question({ id: 7, level: 'merge', lookBack: true, options }) });
    const html = render([answered]);

    expect(html).toContain('>Leave it parked<');
    expect(html).not.toContain('Decided without you');
    expect(html).not.toContain('>Keep<');
    expect(render([three[0], answered])).toContain('Then 1 more to answer<');
  });
});

describe('BallotCards, a split that cut one ticket', () => {
  const cut = { key: 'PRJ-2', moved: 2, total: 5, standsAlone: 'The page works without the provider.', commentId: 91 };
  const marked: BallotQuestion = {
    ...ask({ id: 7, level: 'build', options, undo: 'easy', settle: null }, 2),
    split: { key: 'PRJ-9', fromKey: 'PRJ-1', by: 'a-session', setAside: 1, cut },
  };

  it('says how many criteria were set aside, quotes why the rest is worth landing and links the comment', () => {
    const html = render([marked]).replace(/<!-- -->/g, '');

    expect(html).toContain('2 of 5 criteria set aside from');
    expect(html).toContain('href="/issues/PRJ-2"');
    expect(html).toContain('<blockquote class="hatch-ballot-split-why">The page works without the provider.</blockquote>');
    expect(html).toContain('href="/issues/PRJ-2#comment-91"');
    expect(html).toContain('>See the comment<');
    expect(html).not.toContain('tickets aside.');
  });
});
