import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { PictureViewer } from './PictureViewer';

const pictures = [
  { id: 'a', name: 'Board' },
  { id: 'b', name: 'Card' },
];
const noop = () => undefined;
const view = (index: number) =>
  renderToStaticMarkup(<PictureViewer pictures={pictures} index={index} onIndex={noop} onClose={noop} />);

/** Whether the button with these words is drawn disabled. */
const disabled = (html: string, words: string) => {
  const button = html.split('<button').find((part) => part.includes(`>${words}</`));
  expect(button).toBeDefined();
  return button!.includes('disabled=""');
};

describe('PictureViewer', () => {
  it('is a dialog titled with the picture name, holding the picture', () => {
    const html = view(1);

    expect(html).toContain('role="dialog"');
    expect(html).toContain('>Card</h3>');
    expect(html).toContain('src="/api/images/b"');
    expect(html).toContain('aria-label="Close"');
    expect(html).toContain('2 of 2');
  });

  it('draws an empty frame, and no picture, where the id is null', () => {
    const html = renderToStaticMarkup(
      <PictureViewer pictures={[{ id: null, name: 'Plain' }]} index={0} onIndex={noop} onClose={noop} />,
    );

    expect(html).toContain('>Plain</h3>');
    expect(html).toContain('<div class="hatch-picture-viewer-image empty" aria-hidden="true"></div>');
    expect(html).not.toContain('<img');
  });

  it('cannot step past either end', () => {
    expect(disabled(view(0), 'Previous')).toBe(true);
    expect(disabled(view(0), 'Next')).toBe(false);
    expect(disabled(view(1), 'Previous')).toBe(false);
    expect(disabled(view(1), 'Next')).toBe(true);
  });

  it('draws what a caller adds under the picture on screen', () => {
    const html = renderToStaticMarkup(
      <PictureViewer pictures={pictures} index={1} onIndex={noop} onClose={noop} below={(p, i) => <span>pick {p.name} {i}</span>} />,
    );

    expect(html).toMatch(/pick (<!-- -->)?Card/);
    expect(html.indexOf('pick')).toBeGreaterThan(html.indexOf('hatch-picture-viewer-image'));
  });
});
