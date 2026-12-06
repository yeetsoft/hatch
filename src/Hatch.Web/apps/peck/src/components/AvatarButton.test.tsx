import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { AvatarButton } from './AvatarButton';

describe('<AvatarButton>', () => {
  const markup = renderToStaticMarkup(<AvatarButton name="Ada Lovelace" />);

  it('is a button that names the person and says it opens a dialog', () => {
    expect(markup).toMatch(/<button type="button" class="peck-avatar-button" aria-label="Signed in as Ada Lovelace" aria-haspopup="dialog">/);
  });

  it('keeps the circle and the name inside it', () => {
    expect(markup).toMatch(/<button[^>]*><span class="peck-avatar"[^>]*>A<\/span><span class="peck-name">Ada Lovelace<\/span><\/button>/);
  });

  it('draws no sheet until pressed', () => {
    expect(markup).not.toContain('<dialog');
  });
});
