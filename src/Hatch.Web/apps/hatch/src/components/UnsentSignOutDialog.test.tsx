import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { UnsentSignOutDialog } from './UnsentSignOutDialog';

const noop = () => undefined;

describe('UnsentSignOutDialog', () => {
  it('renders nothing when shut', () => {
    expect(renderToStaticMarkup(<UnsentSignOutDialog unsent={null} onStay={noop} onLose={noop} />)).toBe('');
  });

  it('says how many changes have not been sent', () => {
    const html = renderToStaticMarkup(<UnsentSignOutDialog unsent={2} onStay={noop} onLose={noop} />);

    expect(html).toContain('2 changes');
    expect(html).toContain('not been sent to Hatch');
  });

  it('says one change in the singular', () => {
    const html = renderToStaticMarkup(<UnsentSignOutDialog unsent={1} onStay={noop} onLose={noop} />);

    expect(html).toContain('1 change<');
    expect(html).not.toContain('1 changes');
  });

  it('offers Stay signed in, and a red Sign out and lose them', () => {
    const html = renderToStaticMarkup(<UnsentSignOutDialog unsent={2} onStay={noop} onLose={noop} />);

    expect(html).toMatch(/hatch-btn--danger[^>]*>Sign out and lose them/);
    expect(html).not.toMatch(/hatch-btn--danger[^>]*>Stay signed in/);
  });

  it('puts the focus on Stay signed in, and nowhere on losing', () => {
    const html = renderToStaticMarkup(<UnsentSignOutDialog unsent={2} onStay={noop} onLose={noop} />);

    expect(html).toMatch(/<button[^>]*autofocus[^>]*>Stay signed in/i);
    expect(html).not.toMatch(/<button[^>]*autofocus[^>]*>Sign out and lose them/i);
  });
});
