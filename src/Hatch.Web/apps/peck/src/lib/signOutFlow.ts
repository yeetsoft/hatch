/**
 * What the sign-out sheet is doing: reading what signing out would leave
 * behind, offering it, asking over it, sending first, or signing out. A store
 * with no screen, so every branch is tested without a browser. The sheet draws
 * `get()` and calls what the buttons say.
 */
import { decideSignOut, type Leaving } from '../keep/signOut';

export type SignOutState =
  | { kind: 'reading' }
  /** Nothing waits. */
  | { kind: 'clear' }
  /** `unsent` changes wait, and there is signal to send them first. */
  | { kind: 'ask-send'; unsent: number }
  /**
   * Changes wait and cannot be sent now: there is no signal, or sending first
   * left them. `unsent` is null where the phone would not say what it holds.
   * `after` says what sending first left behind.
   */
  | { kind: 'ask-stay'; unsent: number | null; after?: 'aside' | 'unsent' }
  | { kind: 'sending' }
  | { kind: 'signing-out' };

export type SignOutDeps = {
  leaving(): Promise<Leaving>;
  sendFirst(): Promise<unknown>;
  signOut(): Promise<'signed-out' | 'owed'>;
  /**
   * Called once Hatch has been told. Where the call is only owed there is
   * nothing to do here: the app already draws the signed-out page.
   */
  signedOut(): void;
};

export type SignOutFlow = ReturnType<typeof createSignOutFlow>;

const READING: SignOutState = { kind: 'reading' };

export function createSignOutFlow(deps: SignOutDeps) {
  let state: SignOutState = READING;
  // Moves each time the sheet opens or closes: what was started before is dropped.
  let opening = 0;
  const listeners = new Set<() => void>();

  function set(next: SignOutState) {
    state = next;
    for (const listener of [...listeners]) listener();
  }

  async function read(): Promise<Leaving | null> {
    try {
      return await deps.leaving();
    } catch {
      // A phone that will not say is asked about, never cleared unasked.
      return null;
    }
  }

  function offer(left: Leaving | null): SignOutState {
    if (!left) return { kind: 'ask-stay', unsent: null };
    const choice = decideSignOut(left);
    return choice === 'clear' ? { kind: 'clear' } : { kind: choice, unsent: left.waiting + left.aside };
  }

  async function leave() {
    set({ kind: 'signing-out' });
    // Not tied to the sheet: signing out takes the sheet down before Hatch answers.
    if ((await deps.signOut()) === 'signed-out') deps.signedOut();
  }

  return {
    get: (): SignOutState => state,
    subscribe(listener: () => void): () => void {
      listeners.add(listener);
      return () => void listeners.delete(listener);
    },
    /** The sheet opened: reads what waits. Answers what to call when it closes. */
    open(): () => void {
      const mine = ++opening;
      set(READING);
      void read().then((left) => {
        if (mine === opening) set(offer(left));
      });
      return () => void opening++;
    },
    /** `Sign out`, offered where nothing waited. Looks again first: another window may have made a change since. */
    async signOut(): Promise<void> {
      if (state.kind !== 'clear') return;
      const mine = opening;
      set(READING);
      const next = offer(await read());
      if (mine !== opening) return;
      if (next.kind === 'clear') await leave();
      else set(next);
    },
    /** `Send them first`: signs out only where nothing is left, and the sheet is still open. */
    async sendFirst(): Promise<void> {
      if (state.kind !== 'ask-send') return;
      const mine = opening;
      set({ kind: 'sending' });
      try {
        await deps.sendFirst();
      } catch {
        // What is left is read below, however the send ended.
      }
      const left = await read();
      if (mine !== opening) return;
      if (!left) set({ kind: 'ask-stay', unsent: null });
      else if (decideSignOut(left) === 'clear') await leave();
      else set({ kind: 'ask-stay', unsent: left.waiting + left.aside, after: left.aside > 0 ? 'aside' : 'unsent' });
    },
    /** `Sign out and lose them`. */
    async lose(): Promise<void> {
      if (state.kind !== 'ask-send' && state.kind !== 'ask-stay') return;
      await leave();
    },
  };
}
