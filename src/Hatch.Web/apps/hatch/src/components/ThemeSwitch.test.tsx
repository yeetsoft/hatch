import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { HolidaysLine, ThemeProvider, ThemeSwitch } from '@hatch/ui';
import type { HolidayLine } from '@hatch/ui/holiday';

/* A static render, as TopBar.test.tsx does: no jsdom here, so this holds the
   structure and the names a screen reader gets. The behaviour - roll, paste,
   refuse, copy - is for the driver. */
function render() {
  return renderToStaticMarkup(
    <ThemeProvider>
      <ThemeSwitch />
    </ThemeProvider>,
  );
}

describe('ThemeSwitch', () => {
  const html = render();

  it('keeps its three radios under a Theme legend', () => {
    expect(html.match(/type="radio"/g)).toHaveLength(3);
    expect(html).toMatch(/<legend[^>]*>Theme<\/legend>/);
  });

  it('puts the palette line after the radios', () => {
    expect(html.indexOf('role="switch"')).toBeGreaterThan(html.lastIndexOf('type="radio"'));
  });

  it('has a Random switch, off with no palette stored', () => {
    expect(html).toMatch(/<input[^>]*type="checkbox"[^>]*role="switch"/);
    expect(html).not.toMatch(/role="switch"[^>]*checked/);
    expect(html).toContain('>Random<');
  });

  it('has a named dice, disabled while Random is off', () => {
    expect(html).toMatch(/<button[^>]*aria-label="Roll a new theme"[^>]*disabled/);
  });

  it('has a labelled seed field and a named copy button, disabled with no seed', () => {
    expect(html).toMatch(/<input[^>]*aria-label="Theme seed"/);
    expect(html).toMatch(/<button[^>]*aria-label="Copy seed"[^>]*disabled/);
  });

  it('has a named copy-link button after the copy-seed button, disabled with no seed', () => {
    expect(html).toMatch(/<button[^>]*aria-label="Copy link"[^>]*disabled/);
    expect(html.indexOf('aria-label="Copy link"')).toBeGreaterThan(html.indexOf('aria-label="Copy seed"'));
  });

  it('has a Tune button named by its text, after the dice and enabled while Random is off', () => {
    const tune = html.match(/<button[^>]*>Tune<\/button>/);
    expect(tune).not.toBeNull();
    expect(tune![0]).toContain('type="button"');
    expect(tune![0]).not.toContain('disabled');
    expect(tune![0]).not.toContain('aria-label');
    expect(html.indexOf('>Tune<')).toBeGreaterThan(html.indexOf('aria-label="Roll a new theme"'));
    expect(html.indexOf('>Tune<')).toBeLessThan(html.indexOf('aria-label="Theme seed"'));
  });

  it('draws no configurator until Tune is pressed', () => {
    expect(html).not.toContain('role="dialog"');
  });

  it('has a status region for the copy announcement, and no alert until a seed is refused', () => {
    expect(html).toMatch(/<span[^>]*role="status"/);
    expect(html).not.toContain('role="alert"');
  });
});

describe('HolidaysLine', () => {
  const line = (over: Partial<HolidayLine>): HolidayLine => ({
    drawn: true,
    on: true,
    trying: false,
    parts: [{ text: 'Next: New Year\u2019s Eve, Dec 31' }],
    text: 'Next: New Year\u2019s Eve, Dec 31',
    ...over,
  });
  const draw = (l: HolidayLine) => renderToStaticMarkup(<HolidaysLine line={l} onSwitch={() => {}} onTakeOff={() => {}} />);

  it('draws nothing for a line that is not drawn, and none in the bar with no window', () => {
    expect(draw(line({ drawn: false, parts: [], text: '' }))).toBe('');
    expect(render()).not.toContain('>Holidays<');
  });

  it('draws a named switch, on, pointing at its note', () => {
    const html = draw(line({}));
    expect(html).toMatch(/<input[^>]*type="checkbox"[^>]*role="switch"/);
    expect(html).toMatch(/<input[^>]*checked/);
    expect(html).toContain('>Holidays<');
    const described = html.match(/aria-describedby="([^"]+)"/)![1];
    expect(html).toContain(`id="${described}"`);
    expect(html.slice(html.indexOf(`id="${described}"`))).toContain('Next: New Year');
    expect(html).not.toContain('Take it off');
  });

  it('draws the switch off', () => {
    const html = draw(line({ on: false, parts: [{ text: 'Off in this browser' }], text: 'Off in this browser' }));
    expect(html).not.toMatch(/<input[^>]*checked/);
    expect(html).toContain('Off in this browser');
  });

  it('puts the holiday of the day in bold', () => {
    const html = draw(line({ parts: [{ text: 'Christmas Eve', strong: true }, { text: ' today' }], text: 'Christmas Eve today' }));
    expect(html).toContain('<strong>Christmas Eve</strong> today');
  });

  it('offers Take it off only while a look is being tried', () => {
    const html = draw(line({ trying: true, parts: [{ text: 'Trying on ' }, { text: 'Halloween', strong: true }], text: 'Trying on Halloween' }));
    expect(html).toContain('<strong>Halloween</strong>');
    expect(html).toMatch(/<button[^>]*type="button"[^>]*>Take it off<\/button>/);
  });

  it('does not borrow Random\u2019s class', () => {
    expect(draw(line({}))).not.toContain('hatch-theme-picker__random');
  });
});
