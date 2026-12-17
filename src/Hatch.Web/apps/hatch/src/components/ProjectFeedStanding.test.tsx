import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { ProjectFeedStanding } from './ProjectFeedStanding';

describe('ProjectFeedStanding', () => {
  it('draws the sentence as a muted hint', () => {
    const html = renderToStaticMarkup(<ProjectFeedStanding sentence="HA: 4 ideas waiting against a floor of 6, 2 of them on the Pitches page." />);
    expect(html).toContain('HA: 4 ideas waiting against a floor of 6, 2 of them on the Pitches page.');
    expect(html).toContain('text-muted');
  });

  it('draws nothing where there is no sentence', () => {
    expect(renderToStaticMarkup(<ProjectFeedStanding sentence={null} />)).toBe('');
  });
});
