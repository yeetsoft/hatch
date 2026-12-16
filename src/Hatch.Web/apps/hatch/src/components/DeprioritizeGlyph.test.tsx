import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { DeprioritizeGlyph } from './DeprioritizeGlyph';

describe('DeprioritizeGlyph', () => {
  it('draws an unfilled outline at rest', () => {
    const html = renderToStaticMarkup(<DeprioritizeGlyph state="outline" />);
    expect(html).toContain('fill="none"');
    expect(html).not.toContain('<clipPath');
    expect(html).not.toContain('fill="currentColor"');
  });

  it('fills the whole shape at its own level', () => {
    const html = renderToStaticMarkup(<DeprioritizeGlyph state="filled" />);
    expect(html).toContain('<polygon');
    expect(html).toContain('fill="currentColor"');
    expect(html).not.toContain('fill="none"');
    expect(html).not.toContain('clip-path');
  });

  it('is the up arrow turned over: the point at the bottom', () => {
    const html = renderToStaticMarkup(<DeprioritizeGlyph state="outline" />);
    expect(html).toContain('points="12,21 19,13 15,13 15,4 9,4 9,13 5,13"');
  });

  it('fills only the left half while active, over an outline of the whole shape', () => {
    const html = renderToStaticMarkup(<DeprioritizeGlyph state="half" />);
    expect(html).toContain('fill="none"');
    expect(html).toContain('<clipPath');
    expect(html).toContain('fill="currentColor"');
    expect([...html.matchAll(/<polygon/g)]).toHaveLength(2);
  });
});
