import { handledRefusal } from '@hatch/ui/signIn';

/** What Peck's page knows about who is looking at it. */
export type PeckMe =
  | { kind: 'loading' }
  | { kind: 'named'; name: string }
  | { kind: 'signed-out' }
  | { kind: 'error' };

/**
 * Asks Hatch who is at this browser. The sign-in is Hatch's own cookie, so
 * Peck holds no key and no token.
 *
 * A refusal the shared sign-in takes is answered as still loading: the browser
 * is on its way to sign in, and there is nothing to draw in the meantime. A 204,
 * or `kind: "none"`, is a browser Hatch cannot name.
 */
export async function readMe(): Promise<PeckMe> {
  try {
    const response = await fetch('/api/me', { credentials: 'same-origin' });

    if (await handledRefusal(response)) return { kind: 'loading' };
    if (response.status === 204) return { kind: 'signed-out' };
    if (!response.ok) return { kind: 'error' };

    const body = (await response.json()) as { kind?: unknown; name?: unknown } | null;
    if (body?.kind === 'none') return { kind: 'signed-out' };

    return typeof body?.name === 'string' && body.name !== ''
      ? { kind: 'named', name: body.name }
      : { kind: 'error' };
  } catch {
    return { kind: 'error' };
  }
}
