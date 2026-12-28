import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { sessionsRefuse } from '../lib/runners';
import { RunnerConversationsCard } from './RunnerConversationsCard';
import type { Runner, RunnerSession } from '../types';

vi.mock('../lib/clientLogger', () => ({ clientLogger: { error: () => {} } }));

const runner = (over: Partial<Runner> = {}) =>
  ({ name: 'Nimbus', retiredAt: null, revokedAt: null, conversationsOff: false, canSwitchConversations: true, ...over }) as unknown as Runner;
const loop = (over: Partial<RunnerSession> = {}) => ({ kind: 'loop', ...over }) as unknown as RunnerSession;
const draw = (r: Runner, live: RunnerSession[] = []) =>
  renderToStaticMarkup(<RunnerConversationsCard runner={r} live={live} reload={async () => {}} />);

describe('the conversations switch', () => {
  it('is a box, checked while conversations are on, for the owner', () => {
    const html = draw(runner());
    expect(html).toContain('Answer conversations');
    expect(html).toMatch(/type="checkbox"[^>]*checked=""/);
    expect(html).not.toContain('Save');
  });

  it('is unchecked once the owner has turned conversations off', () => {
    expect(draw(runner({ conversationsOff: true }))).not.toMatch(/checked=""/);
  });

  it('is muted text with no box for anyone but the owner, an admin included', () => {
    const html = draw(runner({ canSwitchConversations: false, conversationsOff: true }));
    expect(html).not.toContain('checkbox');
    expect(html).toContain('Its owner has turned conversations off.');
    expect(draw(runner({ canSwitchConversations: undefined }))).not.toContain('checkbox');
  });

  it('is not drawn for a retired runner or a revoked key', () => {
    expect(draw(runner({ retiredAt: '2026-03-01T00:00:00Z' }))).toBe('');
    expect(draw(runner({ revokedAt: '2026-03-01T00:00:00Z' }))).toBe('');
  });

  it('says what its sessions say where every live loop offers none, whatever the box reads', () => {
    const refusing = [loop({ conversations: false, conversationsWhy: 'no agent on this machine' })];
    expect(sessionsRefuse(refusing)).toBe('no agent on this machine');
    expect(draw(runner(), refusing)).toContain('Off: no agent on this machine');
    expect(draw(runner(), [...refusing, loop({ conversations: true })])).not.toContain('Off:');
    expect(draw(runner(), [])).not.toContain('Off:');
  });
});
