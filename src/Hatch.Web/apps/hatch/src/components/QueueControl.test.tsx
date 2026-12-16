import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { QueueButton, QueueControl } from './QueueControl';

describe('QueueButton', () => {
  it('draws the glyph alone by default, with its tooltip as the name', () => {
    const html = renderToStaticMarkup(<QueueButton onOpen={() => {}} />);

    expect(html).toContain('hatch-queue-control');
    expect(html).not.toContain('Work queue');
    expect(html).toContain('aria-label="Open the work queue');
  });

  it('writes its name beside the glyph when named, keeping the label', () => {
    const html = renderToStaticMarkup(<QueueButton onOpen={() => {}} named />);

    expect(html).toContain('<span class="hatch-control-name">Work queue</span>');
    expect(html).toContain('aria-label="Open the work queue');
  });
});

describe('QueueControl', () => {
  it('draws its button beside the modal', () => {
    const html = renderToStaticMarkup(<QueueControl cards={[]} runners={null} onTake={() => {}} />);

    expect(html).toContain('hatch-queue-control');
  });

  it('draws no button when bare, for a phone that keeps it in the Filters section', () => {
    const html = renderToStaticMarkup(<QueueControl cards={[]} runners={null} onTake={() => {}} bare />);

    expect(html).not.toContain('hatch-queue-control');
    expect(html).not.toContain('<button');
  });
});
