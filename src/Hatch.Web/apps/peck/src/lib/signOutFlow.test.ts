import { describe, expect, it, vi } from 'vitest';
import type { Leaving } from '../keep/signOut';
import { createSignOutFlow, type SignOutDeps } from './signOutFlow';

const nothing: Leaving = { waiting: 0, aside: 0, signal: true };

/** A flow over answers a test sets: `held.left` is what `leaving()` says now. */
function setup(left: Leaving = nothing) {
  const held = { left, result: 'signed-out' as 'signed-out' | 'owed' };
  const deps = {
    leaving: vi.fn(async () => held.left),
    sendFirst: vi.fn<SignOutDeps['sendFirst']>(async () => {}),
    signOut: vi.fn(async () => held.result),
    signedOut: vi.fn(),
  };
  const flow = createSignOutFlow(deps);
  return { held, deps, flow };
}

const settle = () => new Promise((resolve) => setTimeout(resolve, 0));

async function opened(left?: Leaving) {
  const made = setup(left);
  const close = made.flow.open();
  await settle();
  return { ...made, close };
}

describe('opening the sheet', () => {
  it('is reading until the phone has said what waits', () => {
    const { flow } = setup();
    flow.open();

    expect(flow.get()).toEqual({ kind: 'reading' });
  });

  it('is clear with nothing waiting, and signs nobody out unasked', async () => {
    const { flow, deps } = await opened();

    expect(flow.get()).toEqual({ kind: 'clear' });
    expect(deps.signOut).not.toHaveBeenCalled();
  });

  it('asks to send first with changes waiting and signal, counting those set aside', async () => {
    const { flow } = await opened({ waiting: 2, aside: 1, signal: true });

    expect(flow.get()).toEqual({ kind: 'ask-send', unsent: 3 });
  });

  it('asks to stay with changes waiting and no signal', async () => {
    const { flow } = await opened({ waiting: 1, aside: 0, signal: false });

    expect(flow.get()).toEqual({ kind: 'ask-stay', unsent: 1 });
  });

  it('asks to stay, with no count, where the phone will not say', async () => {
    const { flow, deps } = setup();
    deps.leaving.mockRejectedValue(new Error('storage'));
    flow.open();
    await settle();

    expect(flow.get()).toEqual({ kind: 'ask-stay', unsent: null });
  });

  it('tells its listeners, and stops when one leaves', async () => {
    const { flow } = setup();
    const heard = vi.fn();
    const stop = flow.subscribe(heard);
    flow.open();
    await settle();
    expect(heard).toHaveBeenCalledTimes(2);

    stop();
    flow.open();
    expect(heard).toHaveBeenCalledTimes(2);
  });

  it('drops an answer that arrives after the sheet closed', async () => {
    const { flow } = setup();
    flow.open()();
    await settle();

    expect(flow.get()).toEqual({ kind: 'reading' });
  });

  it('works when opened again, as a development build does at once', async () => {
    const { flow } = setup();
    flow.open()();
    flow.open();
    await settle();

    expect(flow.get()).toEqual({ kind: 'clear' });
  });
});

describe('Sign out with nothing waiting', () => {
  it('signs out at once, once, and goes on where Hatch was told', async () => {
    const { flow, deps } = await opened();

    await Promise.all([flow.signOut(), flow.signOut()]);

    expect(deps.signOut).toHaveBeenCalledTimes(1);
    expect(deps.signedOut).toHaveBeenCalledTimes(1);
    expect(flow.get()).toEqual({ kind: 'signing-out' });
  });

  it('goes nowhere where telling Hatch is owed', async () => {
    const { flow, deps, held } = await opened();
    held.result = 'owed';

    await flow.signOut();

    expect(deps.signOut).toHaveBeenCalledTimes(1);
    expect(deps.signedOut).not.toHaveBeenCalled();
  });

  it('still goes on where the sheet closed while Hatch was answering', async () => {
    const { flow, deps, close } = await opened();
    deps.signOut.mockImplementation(async () => {
      close();
      return 'signed-out';
    });

    await flow.signOut();

    expect(deps.signedOut).toHaveBeenCalledTimes(1);
  });

  it('asks instead where a change has been made since the sheet opened', async () => {
    const { flow, deps, held } = await opened();
    held.left = { waiting: 1, aside: 0, signal: true };

    await flow.signOut();

    expect(flow.get()).toEqual({ kind: 'ask-send', unsent: 1 });
    expect(deps.signOut).not.toHaveBeenCalled();
  });
});

describe('Send them first', () => {
  const waiting: Leaving = { waiting: 2, aside: 0, signal: true };

  it('shows it is sending, then signs out once nothing is left', async () => {
    const { flow, deps, held } = await opened(waiting);
    const during: string[] = [];
    deps.sendFirst.mockImplementation(async () => {
      during.push(flow.get().kind);
      held.left = nothing;
    });

    await flow.sendFirst();

    expect(during).toEqual(['sending']);
    expect(deps.signOut).toHaveBeenCalledTimes(1);
    expect(deps.signedOut).toHaveBeenCalledTimes(1);
  });

  it('asks again where a change was set aside, though there is signal', async () => {
    const { flow, deps, held } = await opened(waiting);
    deps.sendFirst.mockImplementation(async () => {
      held.left = { waiting: 0, aside: 1, signal: true };
      // What it answers is not what decides: `leaving` is asked again.
      return { waiting: 0, aside: 0 };
    });

    await flow.sendFirst();

    expect(flow.get()).toEqual({ kind: 'ask-stay', unsent: 1, after: 'aside' });
    expect(deps.signOut).not.toHaveBeenCalled();
  });

  it('asks again where some still cannot be sent, with none set aside', async () => {
    const { flow, deps, held } = await opened(waiting);
    deps.sendFirst.mockImplementation(async () => {
      held.left = { waiting: 1, aside: 0, signal: false };
    });

    await flow.sendFirst();

    expect(flow.get()).toEqual({ kind: 'ask-stay', unsent: 1, after: 'unsent' });
    expect(deps.signOut).not.toHaveBeenCalled();
  });

  it('asks again where the send itself failed', async () => {
    const { flow, deps } = await opened(waiting);
    deps.sendFirst.mockRejectedValue(new Error('storage'));

    await flow.sendFirst();

    expect(flow.get()).toEqual({ kind: 'ask-stay', unsent: 2, after: 'unsent' });
  });

  it('signs nobody out where the sheet closed while it was sending', async () => {
    const { flow, deps, held, close } = await opened(waiting);
    deps.sendFirst.mockImplementation(async () => {
      close();
      held.left = nothing;
    });

    await flow.sendFirst();

    expect(deps.signOut).not.toHaveBeenCalled();
  });

  it('is not offered with no signal', async () => {
    const { flow, deps } = await opened({ waiting: 1, aside: 0, signal: false });

    await flow.sendFirst();

    expect(deps.sendFirst).not.toHaveBeenCalled();
  });
});

describe('Sign out and lose them', () => {
  it.each([
    ['with signal', true],
    ['with no signal', false],
  ])('signs out once, even on a double press, %s', async (_, signal) => {
    const { flow, deps } = await opened({ waiting: 1, aside: 0, signal });

    await Promise.all([flow.lose(), flow.lose()]);

    expect(deps.signOut).toHaveBeenCalledTimes(1);
    expect(deps.signedOut).toHaveBeenCalledTimes(1);
    expect(deps.sendFirst).not.toHaveBeenCalled();
  });

  it('goes nowhere where telling Hatch is owed', async () => {
    const { flow, deps, held } = await opened({ waiting: 1, aside: 0, signal: false });
    held.result = 'owed';

    await flow.lose();

    expect(deps.signedOut).not.toHaveBeenCalled();
  });
});
