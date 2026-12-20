import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { PECK_MARK_EGG, PECK_MARK_TICK } from '@hatch/ui/peckMark';
import { PeckMark } from '@hatch/ui/peckMarkIcon';

const maskIds = (markup: string) => [...markup.matchAll(/<mask id="([^"]+)"/g)].map((match) => match[1]);

describe('<PeckMark>', () => {
  const markup = renderToStaticMarkup(<PeckMark />);
  const mask = /<mask [\s\S]*<\/mask>/.exec(markup)?.[0] ?? '';
  const outside = markup.replace(mask, '');

  it('draws the egg in currentColor, cut by the mask', () => {
    const [id] = maskIds(markup);

    expect(outside).toContain(`<path d="${PECK_MARK_EGG}" fill="currentColor" mask="url(#${id})">`);
  });

  it('cuts the tick out inside the mask, and paints it nowhere else', () => {
    expect(mask).toContain(PECK_MARK_TICK);
    expect(mask).toContain('stroke="black"');
    expect(outside).not.toContain(PECK_MARK_TICK);
  });

  it('names no hex colour', () => {
    expect(markup).not.toMatch(/#[0-9a-f]{3,8}\b/i);
  });

  it('is hidden from readers and never focused', () => {
    expect(markup).toContain('aria-hidden="true"');
    expect(markup).toContain('focusable="false"');
  });

  it('takes its height from size and keeps the 20 by 24 box', () => {
    expect(markup).toContain('width="20" height="24"');
    expect(renderToStaticMarkup(<PeckMark size={48} className="big" />)).toContain(
      'class="big" width="40" height="48"',
    );
  });

  it('gives two marks on one page two mask ids', () => {
    const ids = maskIds(
      renderToStaticMarkup(
        <>
          <PeckMark />
          <PeckMark />
        </>,
      ),
    );

    expect(ids).toHaveLength(2);
    expect(new Set(ids).size).toBe(2);
  });
});
