import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { TITLE_MOST, TOO_LONG } from '../lib/captureLine';
import { SplitBody } from './SplitSheet';

const draw = (over: Partial<Parameters<typeof SplitBody>[0]> = {}) => renderToStaticMarkup(<SplitBody current="Write it up" first="Write it up" second="" {...over} />);

describe('<SplitBody>', () => {
  it('asks for the first title, holding the todo’s own, and the second, empty', () => {
    const markup = draw();

    expect(markup).toContain('First');
    expect(markup).toContain('value="Write it up"');
    expect(markup).toContain('Second');
    expect(markup).toMatch(/name="second"[^>]*value=""/);
    expect(markup).toMatch(/<button[^>]*type="submit"[^>]*>Split<\/button>/);
  });

  it('keeps Split off until the second says something', () => {
    expect(draw()).toMatch(/<button[^>]*disabled=""[^>]*>Split<\/button>/);
    expect(draw({ second: '   ' })).toMatch(/<button[^>]*disabled=""[^>]*>Split<\/button>/);
    expect(draw({ second: 'Send it' })).not.toContain('disabled=""');
  });

  it('keeps Split off where the first has been emptied', () => {
    expect(draw({ first: '', second: 'Send it' })).toMatch(/<button[^>]*disabled=""[^>]*>Split<\/button>/);
  });

  it('turns Split off and says why under the fields where a title is too long', () => {
    const markup = draw({ second: 'x'.repeat(TITLE_MOST + 1) });

    expect(markup).toMatch(/<button[^>]*disabled=""[^>]*>Split<\/button>/);
    expect(markup).toContain('role="alert"');
    expect(markup).toContain(TOO_LONG.replace("'", '&#x27;'));
    expect(markup).toContain('aria-invalid="true"');
    expect(markup).toContain('aria-describedby="peck-split-too-long"');
  });

  it('says nothing of length for titles the limit allows', () => {
    const markup = draw({ first: 'a'.repeat(TITLE_MOST), second: 'b'.repeat(TITLE_MOST) });

    expect(markup).not.toContain('role="alert"');
    expect(markup).not.toMatch(/<button[^>]*disabled=""[^>]*>Split/);
  });
});
