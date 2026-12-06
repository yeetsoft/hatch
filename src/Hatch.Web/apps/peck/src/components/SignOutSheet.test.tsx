import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { SignOutState } from '../lib/signOutFlow';
import { SignOutBody, type PhoneFacts } from './SignOutSheet';

const body = (state: SignOutState, facts: PhoneFacts = { lists: 3, refreshed: '09:14' }, progress = { sent: 0, of: 0 }) =>
  renderToStaticMarkup(<SignOutBody name="Mary" facts={facts} state={state} progress={progress} />);

/** The words of each button, in the order drawn. */
const buttons = (markup: string) => [...markup.matchAll(/<button[^>]*>([^<]*)<\/button>/g)].map((match) => match[1]);

describe('<SignOutBody>', () => {
  it('says who is signed in, how many lists are on the phone and when they were refreshed', () => {
    const markup = body({ kind: 'clear' });

    expect(markup).toContain('<dt>Signed in as</dt><dd>Mary</dd>');
    expect(markup).toContain('<dt>Lists on this phone</dt><dd class="peck-count">3</dd>');
    expect(markup).toContain('<dt>Last refreshed</dt><dd class="peck-count">09:14</dd>');
  });

  it('says it never refreshed as it is told, and a dash before the phone has answered', () => {
    expect(body({ kind: 'clear' }, { lists: 0, refreshed: 'Not yet' })).toContain('<dd class="peck-count">Not yet</dd>');
    expect(body({ kind: 'reading' }, null)).toContain('<dd class="peck-count">–</dd>');
  });

  it('offers nothing while it reads', () => {
    expect(buttons(body({ kind: 'reading' }))).toEqual([]);
  });

  it('offers Sign out alone with nothing waiting', () => {
    const markup = body({ kind: 'clear' });

    expect(buttons(markup)).toEqual(['Sign out']);
    expect(markup).not.toContain('not been sent');
  });

  it('asks to send first, with the count in the plural', () => {
    const markup = body({ kind: 'ask-send', unsent: 4 });

    expect(markup).toContain('<p>4 changes have not been sent.</p>');
    expect(buttons(markup)).toEqual(['Send them first', 'Sign out and lose them']);
  });

  it('says one change in the singular', () => {
    expect(body({ kind: 'ask-send', unsent: 1 })).toContain('<p>1 change has not been sent.</p>');
    expect(body({ kind: 'ask-stay', unsent: 1 })).toContain('<p>1 change has not been sent.</p>');
  });

  it('asks to stay with no signal', () => {
    const markup = body({ kind: 'ask-stay', unsent: 2 });

    expect(markup).toContain('<p>2 changes have not been sent.</p>');
    expect(markup).not.toContain('role="alert"');
    expect(buttons(markup)).toEqual(['Stay signed in', 'Sign out and lose them']);
  });

  it('says what sending first left behind before asking again', () => {
    expect(body({ kind: 'ask-stay', unsent: 1, after: 'aside' })).toContain('<p role="alert">Hatch set some of what you did aside.</p>');
    expect(body({ kind: 'ask-stay', unsent: 1, after: 'unsent' })).toContain('<p role="alert">Some could not be sent.</p>');
  });

  it('says changes may be unsent where the phone will not say', () => {
    const markup = body({ kind: 'ask-stay', unsent: null });

    expect(markup).toContain('Peck cannot read what waits on this phone');
    expect(buttons(markup)).toEqual(['Stay signed in', 'Sign out and lose them']);
  });

  it('shows how far the send has got, with nothing to press', () => {
    expect(body({ kind: 'sending' }, null, { sent: 1, of: 3 })).toContain('Sending. 1 of 3 sent.');
    expect(body({ kind: 'sending' })).toContain('>Sending.</p>');
    expect(buttons(body({ kind: 'sending' }))).toEqual([]);
  });

  it('says it is signing out, with nothing to press', () => {
    const markup = body({ kind: 'signing-out' });

    expect(markup).toContain('Signing out.');
    expect(buttons(markup)).toEqual([]);
  });
});
