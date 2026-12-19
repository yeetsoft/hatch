import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { CloseGlyph, ExpandGlyph, PlusGlyph } from './AssistantGlyphs';

describe('the panel head glyphs', () => {
  it.each([
    ['PlusGlyph', PlusGlyph, 'M8 3.5v9M3.5 8h9'],
    ['ExpandGlyph', ExpandGlyph, 'M9.5 2.5h4v4M13.5 2.5L9 7M6.5 13.5h-4v-4M2.5 13.5L7 9'],
    ['CloseGlyph', CloseGlyph, 'M3.5 3.5l9 9M12.5 3.5l-9 9'],
  ])('%s is 16px, drawn in the text colour and hidden from assistive tech', (_name, Glyph, path) => {
    const html = renderToStaticMarkup(<Glyph />);
    expect(html).toContain(`<path d="${path}"`);
    expect(html).toContain('width="16"');
    expect(html).toContain('height="16"');
    expect(html).toContain('viewBox="0 0 16 16"');
    expect(html).toContain('stroke="currentColor"');
    expect(html).toContain('aria-hidden="true"');
  });
});
