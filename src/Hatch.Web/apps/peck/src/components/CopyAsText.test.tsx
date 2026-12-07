import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { CopyAsText } from './CopyAsText';

describe('CopyAsText', () => {
  const html = renderToStaticMarkup(<CopyAsText text="Some text" />);

  it('is a button labelled "Copy as text"', () => {
    expect(html).toContain('<button type="button" class="peck-button peck-copy">Copy as text</button>');
  });

  it('always has the status region, empty until it copies', () => {
    expect(html).toContain('<p class="peck-copy-status" role="status"></p>');
  });

  it('shows no box until the browser refuses', () => {
    expect(html).not.toContain('textarea');
  });
});
