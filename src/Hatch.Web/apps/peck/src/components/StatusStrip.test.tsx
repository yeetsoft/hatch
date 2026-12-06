import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it, vi } from 'vitest';
import type { Standing } from '../lib/standing';
import { Sheet } from './Sheet';
import { NeedsYouBody, NoSignalBody, SendingBody, SheetBody, SignedOutBody, StatusStrip, Strip } from './StatusStrip';
import { NO_DETAIL, sheetTitle, stateSentence, stripText, stripWords, type StripDetail } from '../lib/stripWords';

/** The words in some markup, with no tags and the entities read back. */
const words = (markup: string) =>
  markup
    .replace(/<\/?(?:p|h2|h3|li|ol|ul|section|div|button|dialog)\b[^>]*>/g, ' ')
    .replace(/<span class="peck-strip-count/g, ' $&')
    .replace(/<[^>]+>/g, '')
    .replace(/&quot;/g, '"')
    .replace(/&#x27;/g, "'")
    .replace(/&amp;/g, '&')
    .replace(/\s+/g, ' ')
    .trim();

const render = (node: Parameters<typeof renderToStaticMarkup>[0]) => words(renderToStaticMarkup(node));

// The sign-in link carries where the person is.
vi.stubGlobal('location', { pathname: '/peck/lists/FERN', search: '' });

const signedOut = (waiting: number) => ({ kind: 'signed-out', waiting }) as const;
const noSignal = (saved: number) => ({ kind: 'no-signal', saved }) as const;
const sending = (sent: number, of: number) => ({ kind: 'sending', sent, of }) as const;
const needsYou = (aside: number, sent = 0, of = 0) => ({ kind: 'needs-you', aside, sent, of }) as const;

describe('<Strip>', () => {
  it('is nothing where there is nothing to say', () => {
    expect(renderToStaticMarkup(<Strip standing={{ kind: 'clear' }} />)).toBe('');
  });

  it.each([
    [noSignal(6), 'No signal. Everything still works. 6 saved'],
    [noSignal(1), 'No signal. Everything still works. 1 saved'],
    [noSignal(0), 'No signal. Everything still works.'],
    [signedOut(6), 'Signal is back. Sign in to send. 6 waiting'],
    [signedOut(1), 'Signal is back. Sign in to send. 1 waiting'],
    [signedOut(0), 'Signal is back. Sign in to catch up.'],
    [sending(4, 6), 'Back online. Sending. 4 of 6'],
    [sending(1, 1), 'Back online. Sending. 1 of 1'],
    [needsYou(1), 'One needs you.'],
    [needsYou(3), '3 need you.'],
    [needsYou(1, 5, 6), 'Sent 5 of 6. One needs you. 5 of 6'],
    [needsYou(2, 5, 6), 'Sent 5 of 6. 2 need you. 5 of 6'],
  ] as [Standing, string][])('reads %j as "%s"', (standing, text) => {
    expect(stripText(standing)).toBe(text);
    expect(render(<Strip standing={standing} />)).toBe(text);
  });

  it.each([
    [{ kind: 'clear' } as Standing, '', null],
    [noSignal(6), 'No signal. Everything still works.', '6 saved'],
    [noSignal(0), 'No signal. Everything still works.', null],
    [signedOut(6), 'Signal is back. Sign in to send.', '6 waiting'],
    [signedOut(0), 'Signal is back. Sign in to catch up.', null],
    [sending(4, 6), 'Back online. Sending.', '4 of 6'],
    [needsYou(1), 'One needs you.', null],
    [needsYou(1, 5, 6), 'Sent 5 of 6. One needs you.', '5 of 6'],
  ])('splits %j into the message "%s" and the count %j', (standing, message, count) => {
    expect(stripWords(standing)).toEqual({ message, count });
  });

  it('is one button, a class for its state, that opens a dialog', () => {
    const markup = renderToStaticMarkup(<Strip standing={noSignal(2)} />);

    expect(markup).toMatch(/^<button type="button" class="peck-strip peck-strip--no-signal" aria-haspopup="dialog">/);
    expect(renderToStaticMarkup(<Strip standing={signedOut(2)} />)).toContain('peck-strip--signed-out');
    expect(renderToStaticMarkup(<Strip standing={sending(1, 2)} />)).toContain('peck-strip--sending');
    expect(renderToStaticMarkup(<Strip standing={needsYou(1)} />)).toContain('peck-strip--needs-you');
  });

  it('sets the whole count in the label face, and none where there is no count', () => {
    const count = (standing: Standing) => /<span class="peck-strip-count peck-count">([^<]*)<\/span>/.exec(renderToStaticMarkup(<Strip standing={standing} />))?.[1];

    expect(count(noSignal(6))).toBe('6 saved');
    expect(count(sending(4, 6))).toBe('4 of 6');
    expect(count(needsYou(2, 5, 6))).toBe('5 of 6');
    expect(count(noSignal(0))).toBeUndefined();
    expect(count(needsYou(1))).toBeUndefined();
    expect(renderToStaticMarkup(<Strip standing={noSignal(0)} />)).not.toContain('peck-strip-count');
  });

  it('draws a rule under sending, filled to what has been sent', () => {
    const markup = renderToStaticMarkup(<Strip standing={sending(4, 6)} />);

    expect(markup).toContain('class="peck-strip-rule"');
    expect(markup).toContain('style="width:67%"');
    expect(renderToStaticMarkup(<Strip standing={sending(0, 6)} />)).toContain('style="width:0%"');
    expect(renderToStaticMarkup(<Strip standing={noSignal(2)} />)).not.toContain('peck-strip-rule');
  });
});

describe('<StatusStrip>', () => {
  // Rendered on the server, where no effect runs and nothing has been read: clear.
  const markup = renderToStaticMarkup(<StatusStrip />);

  it('always holds a polite live region, empty while there is nothing to say', () => {
    expect(markup).toBe('<p class="peck-sr-only" role="status" aria-live="polite"></p>');
  });
});

describe('what a screen reader is told', () => {
  it.each([
    [{ kind: 'clear' } as Standing, ''],
    [noSignal(6), 'No signal. Everything still works.'],
    [signedOut(6), 'Signal is back. Sign in to send.'],
    [signedOut(0), 'Signal is back. Sign in to catch up.'],
    [sending(4, 6), 'Back online. Sending.'],
    [needsYou(3, 5, 6), 'Something needs you.'],
  ])('says %j as "%s", with no count', (standing, sentence) => {
    expect(stateSentence(standing)).toBe(sentence);
    expect(stateSentence(standing)).not.toMatch(/\d/);
  });
});

describe('the sheets', () => {
  const detail: StripDetail = {
    queue: ['Done 14:02 · Buy milk', 'Added 14:10 · Call Theo'],
    aside: ['Edited 14:05 · Buy milk · Not yours to change'],
    filed: ['HA-3200', 'HA-3201'],
    copyTime: '09:14',
  };

  it('is titled for its state', () => {
    expect(sheetTitle(noSignal(1))).toBe('Waits for signal');
    expect(sheetTitle(signedOut(6))).toBe('Sign in to send 6 changes');
    expect(sheetTitle(signedOut(1))).toBe('Sign in to send 1 change');
    expect(sheetTitle(signedOut(0))).toBe('Sign in to catch up');
    expect(sheetTitle(sending(1, 2))).toBe('Sending what you did offline');
    expect(sheetTitle(needsYou(1))).toBe('Needs you');
  });

  it('says what waits for signal, and what the copy is from', () => {
    expect(render(<NoSignalBody copyTime="09:14" />)).toBe(
      [
        'Filing tickets "Hatch it" is saved, and the ticket is filed when you land.',
        'Your agent It runs on your runner, so asking it waits too.',
        'News from others Others’ changes and moved tickets show when you land. Your copy is from 09:14.',
        'Everything else works here, and each change keeps the time it was made.',
      ].join(' '),
    );
  });

  it('says the first sentence alone where there is no copy yet', () => {
    const text = render(<NoSignalBody copyTime={null} />);

    expect(text).toContain('Others’ changes and moved tickets show when you land.');
    expect(text).not.toContain('Your copy');
  });

  it('lists the queue in order, then what comes next, how many have gone, and each ticket filed', () => {
    const text = render(<SendingBody standing={sending(4, 6)} detail={detail} />);

    expect(text).toBe(
      [
        'Done 14:02 · Buy milk',
        'Added 14:10 · Call Theo',
        'then Peck catches up on what others changed',
        '4 of 6 sent',
        'Filed HA-3200',
        'Filed HA-3201',
      ].join(' '),
    );
    expect(renderToStaticMarkup(<SendingBody standing={sending(4, 6)} detail={detail} />)).toContain('<ol');
  });

  it('shows no filed line where nothing was filed', () => {
    expect(render(<SendingBody standing={sending(1, 2)} detail={NO_DETAIL} />)).not.toContain('Filed');
  });

  it('lists what Hatch held back, each with why', () => {
    expect(render(<NeedsYouBody detail={detail} />)).toBe('Edited 14:05 · Buy milk · Not yours to change');
  });

  it('says the sign-in ran out and that nothing is lost, and offers Sign in and Later', () => {
    const body = renderToStaticMarkup(<SignedOutBody waiting={6} />);

    expect(render(<SignedOutBody waiting={6} />)).toBe(
      'Your Hatch sign-in ran out while you were away. Nothing is lost. The changes stay on this phone until you sign in. Sign in Later',
    );
    // Sign in is a link to Hatch's page that carries where the person was; Later is a button.
    expect(body).toContain('<a class="peck-button" href="/auth/?r=%2Fpeck%2Flists%2FFERN">Sign in</a>');
    expect(body).toContain('<button type="button" class="peck-button peck-button--quiet">Later</button>');
  });

  it('says there is nothing to send where nothing waits', () => {
    const text = render(<SignedOutBody waiting={0} />);

    expect(text).toContain('Nothing is lost.');
    expect(text).not.toContain('The changes stay');
  });

  it('picks the body for the state, and none for none', () => {
    expect(render(<SheetBody standing={signedOut(6)} detail={detail} />)).toContain('Nothing is lost.');
    expect(render(<SheetBody standing={noSignal(1)} detail={detail} />)).toContain('Filing tickets');
    expect(render(<SheetBody standing={sending(1, 2)} detail={detail} />)).toContain('1 of 2 sent');
    expect(render(<SheetBody standing={needsYou(1)} detail={detail} />)).toContain('Not yours to change');
    expect(render(<SheetBody standing={{ kind: 'clear' }} detail={detail} />)).toBe('');
  });
});

describe('<Sheet>', () => {
  const markup = renderToStaticMarkup(
    <Sheet title="Waits for signal" onClose={() => {}}>
      <p>Inside</p>
    </Sheet>,
  );

  it('is a native dialog named by its title', () => {
    expect(markup).toMatch(/^<dialog class="peck-sheet" aria-labelledby="([^"]+)">/);
    const id = /aria-labelledby="([^"]+)"/.exec(markup)![1];
    expect(markup).toContain(`<h2 id="${id}">Waits for signal</h2>`);
  });

  it('has a close button and holds what it is given', () => {
    expect(markup).toContain('<button type="button" class="peck-sheet-close">Close</button>');
    expect(markup).toContain('<p>Inside</p>');
  });
});
