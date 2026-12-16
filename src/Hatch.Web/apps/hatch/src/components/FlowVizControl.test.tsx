import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { FlowVizControl } from './FlowVizControl';

describe('FlowVizControl', () => {
  it('pins aria-pressed off, unpressed', () => {
    const html = renderToStaticMarkup(<FlowVizControl on={false} onToggle={() => {}} />);

    expect(html).toContain('aria-pressed="false"');
  });

  it('pins aria-pressed on, pressed', () => {
    const html = renderToStaticMarkup(<FlowVizControl on={true} onToggle={() => {}} />);

    expect(html).toContain('aria-pressed="true"');
    expect(html).toContain('hatch-flow-viz-control active');
  });

  it('writes its name beside the glyph only when named, keeping the label', () => {
    const plain = renderToStaticMarkup(<FlowVizControl on={false} onToggle={() => {}} />);
    const named = renderToStaticMarkup(<FlowVizControl on={false} onToggle={() => {}} named />);

    expect(plain).not.toContain('Flow view');
    expect(named).toContain('<span class="hatch-control-name">Flow view</span>');
    expect(named).toContain('aria-label="Band every card with its place in the work queue"');
  });
});
