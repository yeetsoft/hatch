import { PeckMark } from '@hatch/ui/peckMarkIcon';
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';

describe('PeckMark', () => {
  it('draws the egg in currentColor, with the tick cut out by a mask, by default', () => {
    const html = renderToStaticMarkup(<PeckMark />);

    expect(html).toContain('fill="currentColor"');
    expect(html).toContain('<mask');
    expect(html).not.toContain('peck-mark--bar');
    expect(html).not.toContain('--peck-mark');
    expect(html).not.toContain('peck-mark__paint');
  });

  it('paints the egg in --peck-mark and the tick in --on-peck-mark when paint is "bar"', () => {
    const html = renderToStaticMarkup(<PeckMark paint="bar" />);

    expect(html).toContain('class="peck-mark--bar"');
    expect(html).toContain('fill:var(--peck-mark)');
    expect(html).toContain('stroke:var(--on-peck-mark)');
    expect(html).toMatch(/<path d="m6\.2 13\.6[^>]*style="stroke:var\(--on-peck-mark\)"/);
  });

  it('keeps the cut-out drawing beside the paint, for forced colours', () => {
    const html = renderToStaticMarkup(<PeckMark paint="bar" />);

    expect(html).toContain('class="peck-mark__paint"');
    expect(html).toContain('class="peck-mark__ink"');
    expect(html).toContain('fill="currentColor"');
    expect(html).toContain('<mask');
  });

  it('gives two bar eggs on one page two masks', () => {
    const html = renderToStaticMarkup(
      <>
        <PeckMark paint="bar" />
        <PeckMark paint="bar" />
      </>,
    );
    const ids = [...html.matchAll(/<mask id="([^"]+)"/g)].map((match) => match[1]);

    expect(ids).toHaveLength(2);
    expect(new Set(ids).size).toBe(2);
  });

  it('keeps the class a caller gives, beside the bar one', () => {
    expect(renderToStaticMarkup(<PeckMark paint="bar" className="x" />)).toContain('class="peck-mark--bar x"');
  });
});
