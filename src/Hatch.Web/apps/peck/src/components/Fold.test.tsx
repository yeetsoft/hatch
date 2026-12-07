import { renderToStaticMarkup } from 'react-dom/server';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { Fold } from './Fold';
import { UndoBar } from './UndoBar';

const fold = () => renderToStaticMarkup(<Fold list="AAA" name="done-today" label="Done today" count={3}>body</Fold>);

afterEach(() => vi.unstubAllGlobals());

describe('<Fold>', () => {
  it('is an h2 holding a button that says it is shut, and names its body, which is hidden', () => {
    vi.stubGlobal('localStorage', { getItem: () => null });
    const markup = fold();

    expect(markup).toMatch(/<h2 class="peck-fold-head"><button type="button" class="peck-fold-button" aria-expanded="false" aria-controls="([^"]+)">/);
    const id = /aria-controls="([^"]+)"/.exec(markup)?.[1];
    expect(markup).toContain(`<div id="${id}" class="peck-fold-body" hidden="">body</div>`);
  });

  it('shows its count whether it is shut or open', () => {
    vi.stubGlobal('localStorage', { getItem: () => null });
    expect(fold()).toContain('<span class="peck-count">3</span>');

    vi.stubGlobal('localStorage', { getItem: () => 'open' });
    expect(fold()).toContain('<span class="peck-count">3</span>');
  });

  it('opens as the person left it on this phone', () => {
    const getItem = vi.fn(() => 'open');
    vi.stubGlobal('localStorage', { getItem });
    const markup = fold();

    expect(getItem).toHaveBeenCalledWith('peck.fold.AAA.done-today');
    expect(markup).toContain('aria-expanded="true"');
    expect(markup).not.toContain('hidden=""');
  });

  it('reads as shut, silently, where storage cannot be read', () => {
    vi.stubGlobal('localStorage', {
      getItem: () => {
        throw new Error('storage is off');
      },
    });

    expect(fold()).toContain('aria-expanded="false"');
  });
});

describe('<UndoBar>', () => {
  it('says what was done and offers Undo, in a status', () => {
    const markup = renderToStaticMarkup(<UndoBar title="Buy seed" onUndo={() => {}} />);

    expect(markup).toContain('role="status"');
    expect(markup).toContain('Done: Buy seed');
    expect(markup).toContain('>Undo</button>');
  });

  it('says Dropped, not Done, for a todo that was dropped', () => {
    const markup = renderToStaticMarkup(<UndoBar what="Dropped" title="Buy seed" onUndo={() => {}} />);

    expect(markup).toContain('Dropped: Buy seed');
    expect(markup).not.toContain('Done:');
  });

  it('sits above the comment bar on a todo’s page, by a class of its own, and the list’s stays at the foot', () => {
    expect(renderToStaticMarkup(<UndoBar onPage title={null} onUndo={() => {}} />)).toContain('class="peck-undo-region peck-undo-region--page"');
    expect(renderToStaticMarkup(<UndoBar title={null} onUndo={() => {}} />)).not.toContain('--page');
    expect(renderToStaticMarkup(<UndoBar withCaptureBar title={null} onUndo={() => {}} />)).toContain('class="peck-undo-region peck-undo-region--capture"');
  });

  it('keeps an empty status on the page between offers, with no button', () => {
    const markup = renderToStaticMarkup(<UndoBar title={null} onUndo={() => {}} />);

    expect(markup).toBe('<div class="peck-undo-region" role="status"></div>');
  });
});
