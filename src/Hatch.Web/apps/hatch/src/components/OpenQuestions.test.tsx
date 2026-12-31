import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { QuestionLevelControl, QuestionOptions, Waiting } from './OpenQuestions';
import { fromComment, openQuestions, type AskedQuestion } from '../lib/questions';
import type { Comment, QuestionLevel, QuestionOption } from '../types';

// renderMarkdown's DOMPurify pair is imported at module load and needs a real
// DOM, which this workspace's tests do not have (plain Node, no jsdom) - the
// same stub ProseClamp.test.tsx uses. The identity stub still lets these tests
// check what the card decided to show.
vi.mock('../lib/markdown', () => ({ renderMarkdown: (source: string) => source }));

const question = (over: Partial<AskedQuestion> = {}): AskedQuestion => ({
  id: 1,
  body: 'Which?',
  author: 'runner',
  askedAt: '2026-11-07T00:00:00Z',
  options: null,
  level: 'hold',
  ...over,
});
const option = (over: Partial<QuestionOption> = {}): QuestionOption => ({
  label: 'alpha',
  detail: null,
  recommended: false,
  ...over,
});
const noop = () => undefined;

const two = [question({ id: 1 }), question({ id: 2 })];
const waiting = (questions: AskedQuestion[], obviated = false, deferred = false) =>
  renderToStaticMarkup(
    <Waiting issueKey="HA-1" questions={questions} obviated={obviated} deferred={deferred} onAnswered={noop} onLeveled={noop} onError={noop} />,
  );
const count = (html: string, needle: string) => html.split(needle).length - 1;

describe('OpenQuestions', () => {
  it('titles the card "Waiting on you" and marks it waiting while the issue is live', () => {
    const html = waiting(two);

    expect(html).toContain('Waiting on you (2)');
    expect(html).toContain('hatch-waiting');
  });

  it('titles the card "Asked" and drops the waiting mark once the issue is obviated', () => {
    const html = waiting(two, true);

    expect(html).toContain('Asked (2)');
    expect(html).not.toContain('hatch-waiting');
    expect(html).not.toContain('Waiting on you');
  });

  it('says a deferred ticket was deferred, not that it shipped, and keeps the answer box', () => {
    const html = waiting(two, true, true);

    expect(html).toContain('Asked (2)');
    expect(html).toContain('deferred');
    expect(html).not.toContain('shipped');
    expect(html).toContain('<input');
  });

  it('says a shipped ticket shipped', () => {
    const html = waiting(two, true, false);

    expect(html).toContain('shipped');
    expect(html).not.toContain('deferred');
  });

  it('draws nothing when there are no questions', () => {
    expect(waiting([])).toBe('');
  });

  it('marks the recommended option, and only that one', () => {
    const html = renderToStaticMarkup(
      <QuestionOptions options={[option({ label: 'alpha', recommended: true }), option({ label: 'beta' })]} onChoose={noop} />,
    );

    expect(html).toContain('alpha<span class="hatch-option-recommended">recommended</span>');
    expect(count(html, 'hatch-option-recommended')).toBe(1);
  });

  it('presses the chosen option and no other', () => {
    const html = renderToStaticMarkup(
      <QuestionOptions options={[option({ label: 'alpha' }), option({ label: 'beta' })]} chosen="alpha" onChoose={noop} />,
    );

    expect(html).toContain('<button');
    expect(count(html, 'aria-pressed="true"')).toBe(1);
    expect(count(html, 'aria-pressed="false"')).toBe(1);
    expect(html).toMatch(/aria-pressed="true"[^>]*>(?:(?!<\/button>).)*alpha/);
  });

  it('draws the options as a static record, with no buttons, when nothing can choose them', () => {
    const html = renderToStaticMarkup(
      <QuestionOptions options={[option({ label: 'alpha' }), option({ label: 'beta' })]} />,
    );

    expect(html).toContain('hatch-options static');
    expect(html).not.toContain('<button');
    expect(html).not.toContain('aria-pressed');
  });

  it('words the answer box for whether the question offered choices', () => {
    const withOptions = waiting([question({ options: [option()] })]);
    const without = waiting([question({ options: null })]);

    expect(withOptions).toContain('Or say something else.');
    expect(without).toContain('The decision, in a sentence.');
    expect(without).not.toContain('Or say something else.');
  });

  it('draws an option detail only when it has one', () => {
    const withDetail = renderToStaticMarkup(
      <QuestionOptions options={[option({ label: 'alpha', detail: 'costs a day' })]} />,
    );
    const without = renderToStaticMarkup(<QuestionOptions options={[option({ label: 'alpha', detail: null })]} />);

    expect(withDetail).toContain('<span class="hatch-option-detail">costs a day</span>');
    expect(without).not.toContain('hatch-option-detail');
  });
});

describe('a choice between designs', () => {
  const designs = [
    option({ label: 'alpha', detail: 'costs a day', picture: 'pic-a', recommended: true }),
    option({ label: 'beta' }),
    option({ label: 'gamma', picture: 'pic-c' }),
  ];
  const cards = (options: QuestionOption[], onChoose?: () => void) =>
    renderToStaticMarkup(<QuestionOptions options={options} onChoose={onChoose} />);

  it('draws cards only when an option has a picture', () => {
    const plain = cards([option({ label: 'alpha', picture: null }), option({ label: 'beta' })], noop);

    expect(plain).toContain('<ul class="hatch-options"><li><button type="button" class="hatch-option"');
    expect(plain).not.toContain('cards');
    expect(plain).not.toContain('hatch-option-picture');
    expect(cards(designs, noop)).toContain('<ul class="hatch-options cards three">');
  });

  it('draws two columns for two or four options, and three otherwise', () => {
    const of = (n: number) =>
      cards(Array.from({ length: n }, (_, i) => option({ label: `o${i}`, picture: i === 0 ? 'pic' : null })), noop);

    expect(of(2)).toContain('class="hatch-options cards"');
    expect(of(4)).toContain('class="hatch-options cards"');
    expect(of(3)).toContain('class="hatch-options cards three"');
    expect(of(5)).toContain('class="hatch-options cards three"');
  });

  it('presses each picture, and draws an empty frame with no press where there is none', () => {
    const html = cards(designs, noop);

    expect(html).toContain('aria-label="Picture of alpha"><img src="/api/images/pic-a" alt="" loading="lazy"/>');
    expect(html).toContain('aria-label="Picture of gamma"');
    expect(html).not.toContain('aria-label="Picture of beta"');
    expect(html).toContain('<div class="hatch-option-picture empty" aria-hidden="true"></div>');
    expect(count(html, 'aria-pressed=')).toBe(3);
  });

  it('keeps the picture presses on a static list, with no choose press', () => {
    const html = cards(designs);

    expect(html).toContain('<ul class="hatch-options cards three static">');
    expect(count(html, '<button')).toBe(2);
    expect(count(html, 'aria-label="Picture of ')).toBe(2);
    expect(html).not.toContain('Choose');
  });

  it('leaves a picture shown on an option out of the row, and draws no row when none is left', () => {
    const pictures = [
      { id: 'pic-a', name: 'Alpha look' },
      { id: 'pic-c', name: 'Gamma look' },
    ];
    const row = (given: typeof pictures) =>
      renderToStaticMarkup(
        <Waiting issueKey="HA-1" questions={[question({ options: designs })]} pictures={given} obviated={false} onAnswered={noop} onLeveled={noop} />,
      );

    const some = row([...pictures, { id: 'pic-d', name: 'Today' }]);
    expect(some).toContain('aria-label="Today"');
    expect(some).not.toContain('aria-label="Alpha look"');
    expect(row(pictures)).not.toContain('hatch-pictures');
  });
});

describe('QuestionLevelControl', () => {
  const control = (level: QuestionLevel, over: { canRaise?: boolean; error?: string | null; busy?: boolean } = {}) =>
    renderToStaticMarkup(
      <QuestionLevelControl
        level={level}
        canRaise={over.canRaise ?? true}
        busy={over.busy ?? false}
        error={over.error ?? null}
        onPick={noop}
      />,
    );

  it.each([
    ['hold', 'nothing moves until this is answered'],
    ['build', 'built but not merged until this is answered'],
    ['merge', 'merges now; the answer is looked over after'],
  ] as const)('says what %s means and marks it as the one pressed', (level, words) => {
    const html = control(level);

    expect(html).toContain(words);
    expect(html).toContain('aria-label="Set level"');
    expect(count(html, 'aria-pressed="true"')).toBe(1);
    expect(count(html, 'aria-pressed="false"')).toBe(2);
    expect(html).toMatch(new RegExp(`aria-pressed="true"[^>]*disabled=""[^>]*>${level}<`));
  });

  it('draws the server\'s refusal beside the control', () => {
    const html = control('hold', { error: 'A question with no recommendation cannot be lowered.' });

    expect(html).toContain('<span class="text-danger">A question with no recommendation cannot be lowered.</span>');
  });

  it('draws no refusal when there is none', () => {
    expect(control('hold')).not.toContain('text-danger');
  });

  it('offers only hold where there is no recommendation, and says why', () => {
    const html = control('hold', { canRaise: false });

    expect(count(html, '<button')).toBe(1);
    expect(html).toContain('>hold<');
    expect(html).not.toContain('>build<');
    expect(html).not.toContain('>merge<');
    expect(html).toContain('offers no recommendation');
  });

  it('does not mention a recommendation where there is one', () => {
    expect(control('hold')).not.toContain('offers no recommendation');
  });

  it('disables every button while a change is in flight', () => {
    const html = control('build', { busy: true });

    expect(count(html, 'disabled=""')).toBe(3);
  });
});

describe('the card at each level', () => {
  const recommended = [option({ recommended: true })];

  it('says nothing is picked up at hold', () => {
    expect(waiting([question({ options: recommended })])).toContain('HA-1 will not be picked up again until these are answered.');
  });

  it('says it builds and waits in review at build', () => {
    const html = waiting([question({ options: recommended, level: 'build' })]);

    expect(html).toContain('HA-1 will be built on the recommendation and wait in review until these are answered.');
  });

  it('says it builds and merges at merge', () => {
    const html = waiting([question({ options: recommended, level: 'merge' })]);

    expect(html).toContain('HA-1 will be built and merged on the recommendation; these wait for a look back.');
  });

  it('follows the strictest question, not the loosest', () => {
    const html = waiting([
      question({ id: 1, options: recommended, level: 'merge' }),
      question({ id: 2, options: recommended, level: 'build' }),
    ]);

    expect(html).toContain('wait in review');
    expect(html).not.toContain('built and merged');
  });

  it('draws a control under each question', () => {
    const html = waiting([question({ id: 1, options: recommended, level: 'build' }), question({ id: 2 })]);

    expect(count(html, 'hatch-question-level-steps')).toBe(2);
  });

  it('draws no control and keeps its own sentence once the issue shipped', () => {
    const html = waiting([question({ options: recommended, level: 'merge' })], true);

    expect(html).not.toContain('hatch-question-level');
    expect(html).toContain('HA-1 shipped with these open.');
    expect(html).not.toContain('built and merged');
  });

  it('says a merge question waits for a look back once the issue shipped', () => {
    const html = waiting([question({ id: 1, level: 'merge' }), question({ id: 2 })], true);

    expect(html).toContain('A question asked at merge waits for a look back');
    expect(html).not.toContain('An answer is welcome, not needed.');
  });

  it('keeps the welcome-not-needed sentence on a shipped ticket with no merge question', () => {
    const html = waiting(two, true);

    expect(html).toContain('HA-1 shipped with these open. An answer is welcome, not needed.');
    expect(html).not.toContain('look back');
  });
});

describe('Not now', () => {
  const PRESS = 'aria-label="Not now: set this work aside"';
  const offered = (questions: AskedQuestion[], over: Partial<Parameters<typeof Waiting>[0]> = {}) =>
    renderToStaticMarkup(
      <Waiting
        issueKey="HA-1"
        questions={questions}
        obviated={false}
        onAnswered={noop}
        onLeveled={noop}
        onNotNow={noop}
        {...over}
      />,
    );

  it('follows the options and stands outside their list', () => {
    const html = offered([question({ options: [option(), option({ label: 'beta' })] })]);

    expect(count(html, PRESS)).toBe(1);
    expect(html.indexOf(PRESS)).toBeGreaterThan(html.indexOf('</ul>', html.indexOf('hatch-options')));
    expect(html).toContain('>Not now</button>');
  });

  it('stands above the answer box on a question in prose', () => {
    const html = offered([question()]);

    expect(html).toContain(PRESS);
    expect(html.indexOf(PRESS)).toBeLessThan(html.indexOf('hatch-answer-box'));
  });

  it('is drawn beside each open question', () => {
    expect(count(offered(two), PRESS)).toBe(2);
  });

  it('is not drawn on a finished or deferred ticket', () => {
    expect(offered(two, { obviated: true })).not.toContain(PRESS);
    expect(offered(two, { obviated: true, deferred: true })).not.toContain(PRESS);
  });

  it('is not drawn on a parked ticket', () => {
    expect(offered(two, { parked: true })).not.toContain(PRESS);
  });

  it('is not drawn on a look-back, and still is on the question beside it', () => {
    expect(count(offered(two, { lookBacks: new Set([2]) }), PRESS)).toBe(1);
  });

  it('is not drawn where the caller gives no press', () => {
    expect(offered(two, { onNotNow: undefined })).not.toContain(PRESS);
  });

  it('is not drawn for a question that is answered or set aside', () => {
    const comment = (id: number, over: Partial<Comment> = {}) =>
      ({ id, kind: 'question', body: 'Which?', author: 'runner', createdAt: '2026-11-07T00:00:00Z', answersId: null, ...over }) as Comment;
    const comments = [
      comment(1),
      comment(2, { kind: 'answer', answersId: 1 }),
      comment(3, { askedAgain: { key: 'HA-2' } }),
    ];

    expect(offered(openQuestions(comments).map((t) => fromComment(t.question)))).not.toContain(PRESS);
  });
});
