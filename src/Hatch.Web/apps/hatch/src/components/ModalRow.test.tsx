import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { Modal, ModalRow } from '@hatch/ui';

/* No jsdom, so this is the markup a row draws and nothing it does: the focus rule is
   `modalAnswersKey`'s test, the scrim click and the focus hand-over are NewIssueSideBySideTests'. */

const count = (html: string, needle: string) => html.split(needle).length - 1;

const noop = () => undefined;

function row(opens: boolean[], open = opens.some(Boolean), after: boolean = true) {
  return renderToStaticMarkup(
    <ModalRow open={open} onScrimClick={noop} after={after ? <button>Another new issue</button> : null}>
      {opens.map((isOpen, i) => (
        <Modal key={i} open={isOpen} onClose={noop} title={`Dialog ${i}`}>
          body {i}
        </Modal>
      ))}
    </ModalRow>,
  );
}

describe('ModalRow', () => {
  it('draws one overlay and one row, whatever the number of dialogs', () => {
    for (const opens of [[true], [true, true], [true, true, true]]) {
      const html = row(opens);
      expect(count(html, 'hatch-modal__overlay')).toBe(1);
      expect(count(html, 'data-modal-row')).toBe(1);
      expect(count(html, 'role="dialog"')).toBe(opens.length);
      expect(count(html, 'aria-modal="true"')).toBe(opens.length);
    }
  });

  it('draws each dialog as a panel only, in the row, labelled by its own title', () => {
    const html = row([true, true]);
    expect(count(html, 'hatch-modal__panel--in-row')).toBe(2);
    const labels = [...html.matchAll(/aria-labelledby="([^"]+)"/g)].map((m) => m[1]);
    expect(new Set(labels).size).toBe(2);
    for (const id of labels) expect(html).toContain(`<h3 id="${id}">`);
  });

  it('draws the button after the last dialog, outside every panel', () => {
    const html = row([true, true]);
    expect(html.indexOf('Another new issue')).toBeGreaterThan(html.lastIndexOf('body 1'));
    expect(html.indexOf('</div><button>Another new issue</button></div></div>')).toBeGreaterThan(-1);
  });

  it('draws only the dialogs that are open', () => {
    const html = row([false, true, false]);
    expect(count(html, 'role="dialog"')).toBe(1);
    expect(html).toContain('Dialog 1');
    expect(html).not.toContain('Dialog 0');
  });

  it('draws nothing visible while none is open, and not the button', () => {
    const html = row([false, false, false]);
    expect(html).not.toContain('hatch-modal__overlay');
    expect(html).not.toContain('data-modal-row');
    expect(html).not.toContain('role="dialog"');
    expect(html).not.toContain('Another new issue');
    expect(html).toContain('hidden');
  });

  it('is left to the caller whether the button is drawn', () => {
    expect(row([true], true, false)).not.toContain('Another new issue');
  });
});

describe('a Modal outside a row', () => {
  const html = renderToStaticMarkup(
    <Modal open onClose={noop} title="Alone">
      body
    </Modal>,
  );

  it('draws its own overlay and a panel that is not in a row', () => {
    expect(count(html, 'hatch-modal__overlay')).toBe(1);
    expect(html).not.toContain('data-modal-row');
    expect(html).not.toContain('hatch-modal__panel--in-row');
  });
});
