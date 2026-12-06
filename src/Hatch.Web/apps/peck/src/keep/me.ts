/** What Peck's page knows about who is looking at it. */
export type PeckMe =
  | { kind: 'loading' }
  | { kind: 'named'; name: string }
  | { kind: 'signed-out' }
  /**
   * Hatch refused: a 401, or a 403 saying `pending_approval`. Nothing here sends
   * the browser anywhere, since a phone holding a copy and a queue must not leave
   * on its own; the page chooses.
   */
  | { kind: 'refused' }
  | { kind: 'error' };

/**
 * Asks Hatch who is at this browser. The sign-in is Hatch's own cookie, so
 * Peck holds no key and no token.
 *
 * A 204, or `kind: "none"`, is a browser Hatch cannot name. A refusal is
 * answered as `refused` and left to the caller: with no copy on the phone the
 * page goes straight to sign in, and with one it stays and keeps everything.
 */
export async function readMe(): Promise<PeckMe> {
  try {
    const response = await fetch('/api/me', { credentials: 'same-origin' });

    if (await isRefusal(response)) return { kind: 'refused' };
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

/** A 401 is no grant. A 403 whose body says `pending_approval` is a grant whose person's role was dropped. */
async function isRefusal(response: Response): Promise<boolean> {
  if (response.status === 401) return true;
  if (response.status !== 403) return false;
  try {
    const body = (await response.clone().json()) as { error?: unknown } | null;
    return body?.error === 'pending_approval';
  } catch {
    return false;
  }
}
