import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { Waiting } from './OpenQuestions';
import { PictureRow } from './PictureRow';
import type { AskedQuestion } from '../lib/questions';

// No DOM here, so DOMPurify cannot load - the same stub OpenQuestions.test.tsx uses.
vi.mock('../lib/markdown', () => ({ renderMarkdown: (source: string) => source }));

const pictures = [
  { id: 'a', name: 'Board' },
  { id: 'b', name: 'Picture 2' },
];
const question: AskedQuestion = { id: 1, body: 'Which?', author: 'runner', askedAt: '2026-11-07T00:00:00Z', options: null, level: 'hold' };
const noop = () => undefined;

describe('PictureRow', () => {
  it('draws each picture as a button named for it', () => {
    const html = renderToStaticMarkup(<PictureRow pictures={pictures} />);

    expect(html).toContain('aria-label="Board"');
    expect(html).toContain('aria-label="Picture 2"');
    expect(html).toContain('src="/api/images/a"');
    expect(html.split('<button').length - 1).toBe(2);
    expect(html).not.toContain('role="dialog"');
  });

  it('draws nothing at all for no pictures', () => {
    expect(renderToStaticMarkup(<PictureRow pictures={[]} />)).toBe('');
    expect(renderToStaticMarkup(<PictureRow />)).toBe('');
  });

  it('sits between a question body and its answer box', () => {
    const html = renderToStaticMarkup(
      <Waiting issueKey="HA-1" questions={[question]} pictures={pictures} obviated={false} onAnswered={noop} onLeveled={noop} />,
    );

    expect(html.indexOf('hatch-pictures')).toBeGreaterThan(html.indexOf('hatch-question-body'));
    expect(html.indexOf('hatch-pictures')).toBeLessThan(html.indexOf('hatch-answer-box'));
  });
});
