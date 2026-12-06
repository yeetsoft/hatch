import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { SourceMark, sourceSentence } from './SourceMark';

describe('<SourceMark>', () => {
  it.each([
    ['meeting', 'From a meeting'],
    ['slack', 'From Slack'],
    ['email', 'From email'],
    ['other', 'From elsewhere'],
    ['', 'From elsewhere'],
    ['smoke-signal', 'From elsewhere'],
  ])('names %s "%s" for a screen reader', (kind, label) => {
    const markup = renderToStaticMarkup(<SourceMark kind={kind} />);

    expect(markup).toContain(`role="img" aria-label="${label}"`);
    expect(markup).toContain('focusable="false"');
  });

  it('draws Slack as a hash, never the comments mark’s speech bubble', () => {
    const slack = renderToStaticMarkup(<SourceMark kind="slack" />);
    const other = renderToStaticMarkup(<SourceMark kind="other" />);

    expect(slack).not.toBe(other);
    expect(slack).toContain('M5.5 2v12');
  });

  it('carries the class it is given', () => {
    expect(renderToStaticMarkup(<SourceMark kind="email" className="peck-row-source" />)).toContain('class="peck-row-source"');
  });
});

describe('sourceSentence', () => {
  it.each([
    ['meeting', 'Fernhill weekly', 'From Fernhill weekly'],
    ['slack', '#support', 'From #support on Slack'],
    ['email', 'ops@example.com', 'From ops@example.com in email'],
    ['other', 'the hallway', 'From the hallway'],
  ])('reads %s with a name "%s" as "%s"', (kind, name, sentence) => {
    expect(sourceSentence(kind, name)).toBe(sentence);
  });

  it('falls back to the label with no name', () => {
    expect(sourceSentence('meeting', null)).toBe('From a meeting');
    expect(sourceSentence('slack', '   ')).toBe('From Slack');
  });
});
