import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it, vi } from 'vitest';
import { ClientReportField } from './ClientReportField';

const draw = (leftOut: boolean) => renderToStaticMarkup(<ClientReportField leftOut={leftOut} onSave={() => {}} />);

describe('<ClientReportField>', () => {
  it('says Included, unpressed, and offers to leave it out', () => {
    const markup = draw(false);

    expect(markup).toContain('>Included<');
    expect(markup).toContain('aria-pressed="false"');
    expect(markup).toContain('aria-label="Client&#x27;s report: included. Leave it out"');
  });

  it('says Left out, pressed, and offers to include it', () => {
    const markup = draw(true);

    expect(markup).toContain('>Left out<');
    expect(markup).toContain('aria-pressed="true"');
    expect(markup).toContain('aria-label="Client&#x27;s report: left out. Include it"');
  });

  it('is a native button of the 44px field kind, so the keyboard works it', () => {
    expect(draw(false)).toMatch(/^<button type="button" class="peck-field-button"/);
  });

  it('sends the opposite of what is shown, and a second tap before Hatch answers flips it back', () => {
    const onSave = vi.fn();
    let shown = false;
    const tap = () => {
      ClientReportField({ leftOut: shown, onSave }).props.onClick();
      // The queued flip is laid over the todo at once, so the page draws it before any answer.
      shown = onSave.mock.lastCall![0];
    };

    tap();
    tap();

    expect(onSave.mock.calls).toEqual([[true], [false]]);
  });
});
