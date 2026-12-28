import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { SettingNote } from './SettingNote';

const draw = (props: Partial<Parameters<typeof SettingNote>[0]>) =>
  renderToStaticMarkup(<SettingNote dirty={false} saved={false} {...props} />);

describe('SettingNote', () => {
  it('says Not saved while the box differs', () => {
    const html = draw({ dirty: true });
    expect(html).toContain('>Not saved<');
    expect(html).toContain('hatch-setting-note');
    expect(html).toContain('role="status"');
  });

  it('says Saved once a save went through', () => {
    const html = draw({ saved: true });
    expect(html).toContain('>Saved<');
    expect(html).not.toContain('Not saved');
  });

  it('says nothing at rest', () => {
    expect(draw({})).toBe('');
  });

  it('says Not saved rather than Saved when both hold', () => {
    const html = draw({ dirty: true, saved: true });
    expect(html).toContain('Not saved');
    expect(html).not.toMatch(/>Saved</);
  });

  it('shows a refusal as danger text in the caller class, and never Saved', () => {
    const html = draw({ saved: true, failure: 'no such emoji', failureClassName: 'hatch-chat-replace__failure' });
    expect(html).toBe('<p class="text-danger hatch-chat-replace__failure">no such emoji</p>');
    expect(html).not.toContain('Saved');
  });
});
