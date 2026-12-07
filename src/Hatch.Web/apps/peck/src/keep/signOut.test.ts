import { describe, expect, it } from 'vitest';
import { clearMarker, decideSignOut, readMarker, writeMarker } from './signOut';
import { fakeSession } from './testKit';

describe('the marker', () => {
  it('reads none where nothing was ever written', () => {
    expect(readMarker(fakeSession())).toBe('none');
  });

  it('round-trips owed and done', () => {
    const session = fakeSession();
    writeMarker(session, 'owed');
    expect(readMarker(session)).toBe('owed');

    writeMarker(session, 'done');
    expect(readMarker(session)).toBe('done');
  });

  it('reads none for anything else written at the key', () => {
    const session = fakeSession();
    session.write('rubbish');
    expect(readMarker(session)).toBe('none');
  });

  it('clears back to none', () => {
    const session = fakeSession();
    writeMarker(session, 'owed');
    clearMarker(session);
    expect(readMarker(session)).toBe('none');
  });
});

describe('decideSignOut', () => {
  it('clears at once with nothing waiting and nothing set aside', () => {
    expect(decideSignOut({ waiting: 0, aside: 0, signal: true })).toBe('clear');
    expect(decideSignOut({ waiting: 0, aside: 0, signal: false })).toBe('clear');
  });

  it('asks to send first where something waits and there is signal', () => {
    expect(decideSignOut({ waiting: 1, aside: 0, signal: true })).toBe('ask-send');
    expect(decideSignOut({ waiting: 0, aside: 1, signal: true })).toBe('ask-send');
  });

  it('asks to stay where something waits and there is no signal', () => {
    expect(decideSignOut({ waiting: 1, aside: 0, signal: false })).toBe('ask-stay');
    expect(decideSignOut({ waiting: 0, aside: 1, signal: false })).toBe('ask-stay');
  });
});
