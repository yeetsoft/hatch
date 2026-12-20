import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { ASSISTANT_MARK_SHARDS, ASSISTANT_MARK_SPARK, AssistantMark } from '@hatch/ui';

describe('AssistantMark', () => {
  it('draws in currentColor, three shards and a spark', () => {
    const html = renderToStaticMarkup(<AssistantMark />);

    expect(html).toContain('fill="currentColor"');
    expect(html.match(/<path /g)).toHaveLength(4);
    expect(ASSISTANT_MARK_SHARDS).toHaveLength(3);
    expect(html).toContain(`d="${ASSISTANT_MARK_SPARK}"`);
  });

  it('leaves nothing to a clip, a mask or a definition', () => {
    const html = renderToStaticMarkup(<AssistantMark />);

    expect(html).not.toMatch(/mask|clip-path|clipPath/i);
    expect(html).not.toContain('<defs');
    expect(html).not.toMatch(/stroke/i);
  });

  it('is decoration, hidden from assistive tech', () => {
    const html = renderToStaticMarkup(<AssistantMark />);

    expect(html).toContain('aria-hidden="true"');
    expect(html).toContain('focusable="false"');
  });

  it('is 20px by default and honours size', () => {
    expect(renderToStaticMarkup(<AssistantMark />)).toContain('width="20" height="20"');
    expect(renderToStaticMarkup(<AssistantMark size={96} />)).toContain('width="96" height="96"');
  });

  it('closes every path', () => {
    for (const d of [...ASSISTANT_MARK_SHARDS, ASSISTANT_MARK_SPARK]) expect(d.trim().endsWith('Z')).toBe(true);
  });
});
