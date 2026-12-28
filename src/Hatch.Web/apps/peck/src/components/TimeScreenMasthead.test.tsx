import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { TimeScreen } from './TimeScreen';

// Its own file: TimeScreen.test.tsx stands the keep in for, and the screen reads it whole.
describe('<TimeScreen> the way back to the board', () => {
  it('carries the Hatch mark at 20 right after the Peck mark and before the title', () => {
    const html = renderToStaticMarkup(<TimeScreen />);
    const peckMark = html.indexOf('class="peck-mark"');
    const hatch = html.indexOf('href="/" class="peck-hatch-entry" aria-label="Hatch" title="Hatch"');

    expect(peckMark).toBeGreaterThanOrEqual(0);
    expect(hatch).toBeGreaterThan(peckMark);
    expect(html.indexOf('<p class="peck-list-masthead-name">Time</p>')).toBeGreaterThan(hatch);
    expect(html).toMatch(/class="peck-hatch-entry"[^>]*><svg[^>]*width="20" height="20"/);
  });
});
