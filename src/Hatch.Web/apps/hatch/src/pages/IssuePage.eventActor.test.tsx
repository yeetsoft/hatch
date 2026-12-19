import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { EventActor } from './IssuePage';
import type { IssueEvent } from '../types';

vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));
vi.mock('../lib/markdown', () => ({ renderMarkdown: (source: string) => source }));

const event = (extra: Partial<IssueEvent> = {}): IssueEvent => ({
  id: 1,
  actor: 'Nimbus',
  kind: 'commented',
  payload: null,
  at: '2026-11-22T10:00:00Z',
  ...extra,
});

describe('EventActor', () => {
  it('reads "Nimbus, for Ada" where a conversation wrote the event', () => {
    expect(renderToStaticMarkup(<EventActor event={event({ for: 'Ada' })} />)).toBe('<span>Nimbus, for Ada</span>');
  });

  it('reads as before where no conversation did', () => {
    expect(renderToStaticMarkup(<EventActor event={event()} />)).toBe('<span>Nimbus</span>');
  });
});
