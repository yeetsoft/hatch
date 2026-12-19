/* The demo has no runner to talk to: no conversation and nobody to start one on,
   so the Assistant page draws its no-runner state. */

import { get, json, type Route } from '../router';

export const routes: Route[] = [
  get('/api/conversations', () => json([])),
  get('/api/conversations/runners', () => json([])),
  get('/api/conversations/unseen', () => json({ count: 0 })),
  get('/api/conversations/:id/receipts', () => json([])),
];
