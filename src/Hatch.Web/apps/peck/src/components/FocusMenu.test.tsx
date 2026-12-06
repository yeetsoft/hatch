import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { Look } from '../lib/focusLook';
import { FocusMenu, FocusMenuChoices } from './FocusMenu';

describe('<FocusMenu>', () => {
  it('is three dots labelled Focus menu that open a dialog, shut at first, with no sheet drawn', () => {
    const markup = renderToStaticMarkup(<FocusMenu look="night" onPick={() => {}} />);

    expect(markup).toMatch(/<button[^>]*class="peck-focus-more"[^>]*aria-label="Focus menu"[^>]*aria-haspopup="dialog"[^>]*aria-expanded="false"/);
    expect(markup.match(/<circle/g)).toHaveLength(3);
    expect(markup).not.toContain('<dialog');
  });
});

describe('<FocusMenuChoices>', () => {
  const choices = (look: Look) => renderToStaticMarkup(<FocusMenuChoices look={look} onPick={() => {}} />);

  it('lists the three looks under a Look legend, Night first', () => {
    const markup = choices('night');

    expect(markup).toContain('<legend class="peck-label">Look</legend>');
    expect(markup.match(/type="radio"/g)).toHaveLength(3);
    expect(markup.indexOf('Night')).toBeLessThan(markup.indexOf('Day'));
    expect(markup.indexOf('Day')).toBeLessThan(markup.indexOf('Orange'));
  });

  it('checks the look that is worn, and only that one', () => {
    for (const look of ['night', 'day', 'orange'] as const) {
      const markup = choices(look);
      expect(markup.match(/checked=""/g)).toHaveLength(1);
      const checked = [...markup.matchAll(/<input[^>]*>/g)].map((m) => m[0]).find((input) => input.includes('checked=""')) ?? '';
      expect(checked).toContain(`value="${look}"`);
    }
  });

  it('draws what it is given under the looks, which is where a later setting goes', () => {
    const markup = renderToStaticMarkup(
      <FocusMenuChoices look="day" onPick={() => {}}>
        <p>Later</p>
      </FocusMenuChoices>,
    );

    expect(markup.indexOf('</fieldset>')).toBeLessThan(markup.indexOf('<p>Later</p>'));
  });
});
