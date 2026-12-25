import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { AreaNextLevels } from './AreaNextLevels';
import type { ReadinessArea, ReadinessCapability, ReadinessProject } from '../types';

vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

const cap = (id: number, level: number, over: Partial<ReadinessCapability> = {}): ReadinessCapability => ({
  id,
  shortName: `Capability ${id}`,
  name: null,
  statement: `Statement ${id}`,
  howToTell: `Run ${id}`,
  level,
  state: 'not_checked',
  stage: 'not_started',
  waitsOnPerson: false,
  newestVerdict: null,
  stoppedHoldingAt: null,
  ambitionKey: null,
  ambitionTitle: null,
  servedBy: [],
  draft: true,
  ...over,
});

const area = (over: Partial<ReadinessArea> = {}): ReadinessArea => ({
  id: 10,
  projectId: 1,
  parentId: null,
  name: 'Billing',
  summary: null,
  level: 4,
  levelName: null,
  levelStage: null,
  stops: null,
  capabilities: [],
  levelThen: null,
  movedAt: null,
  note: null,
  noteBy: null,
  noteAt: null,
  noteStale: false,
  ...over,
});

const project = (a: ReadinessArea): ReadinessProject => ({
  id: 1,
  key: 'AER',
  name: 'Aerial',
  areas: [a],
  shaping: { dailyLimit: 1, filedInDay: 0, waiting: 0, nextMayFileAt: null },
});

const levels = [4, 5, 6].map((level) => ({ level, name: `Name ${level}`, stage: 'build', meaning: '' }));

const draw = (a: ReadinessArea, canShape = true) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <AreaNextLevels area={a} project={project(a)} levels={levels as never} label="Level" scopeKeys={[]} canShape={canShape} onChanged={() => {}} />
    </MemoryRouter>,
  );

const waiting = { state: 'waiting' as const, place: 2, issueKey: null, askedBy: 'maya', askedAt: '2026-12-18T09:00:00Z' };

describe('an area with three drafts', () => {
  const drafted = area({ capabilities: [cap(1, 5), cap(2, 5), cap(3, 6)], goal: undefined });

  it('draws a card for each, by level, with its statement and how to tell', () => {
    const html = draw(drafted);

    expect(html.indexOf('Level 5')).toBeLessThan(html.indexOf('Level 6'));
    for (const n of [1, 2, 3]) {
      expect(html).toContain(`Statement ${n}`);
      expect(html).toContain(`Run ${n}`);
      expect(html).toContain(`aria-label="Keep: Capability ${n}"`);
      expect(html).toContain(`aria-label="Edit: Capability ${n}"`);
      expect(html).toContain(`aria-label="Drop: Capability ${n}"`);
    }
  });

  it('says that raising the goal over a kept draft is the yes', () => {
    expect(draw(drafted)).toContain('Raising the goal over a kept draft is the yes');
  });

  it('draws no footer and no ask until something is decided', () => {
    const html = draw(drafted);

    expect(html).not.toContain('Raise the goal to');
    expect(html).not.toContain('Ask for the next levels');
  });

  it('draws no press for a reader who may not shape the areas', () => {
    const html = draw(drafted, false);

    expect(html).toContain('Statement 1');
    expect(html).not.toContain('Keep:');
    expect(html).not.toContain('Drop:');
  });
});

describe('an area with none', () => {
  it('offers the ask, saying where the drafts would start', () => {
    const html = draw(area({ goal: { level: 5 } as never }));

    expect(html).toContain('No session has drafted levels for Billing.');
    expect(html).toContain('Ask for the next levels');
    expect(html).toContain('aria-label="Shape the next levels: Billing"');
    expect(html).toContain('the levels above Level 5');
  });

  it('says how to get a level drafted where the goal covers one with nothing written', () => {
    const html = draw(area({ goal: { level: 6 } as never, capabilities: [cap(1, 5, { draft: false })] }));

    expect(html).toContain('To have Level 6 drafted, lower the goal first.');
  });

  it('says why a heading cannot be asked for, and offers no ask', () => {
    const html = draw(area({ level: null }));

    expect(html).toContain('It cannot be asked for: a heading, no level of its own.');
    expect(html).not.toContain('Shape the next levels');
  });
});

describe('an area with a shaping in flight', () => {
  it('says its place in line and offers Withdraw, with no ask', () => {
    const html = draw(area({ shaping: waiting }));

    expect(html).toContain('Waiting to be shaped, 2nd in line');
    expect(html).toContain('aria-label="Withdraw: Billing"');
    expect(html).not.toContain('Ask for the next levels');
  });

  it('links the ticket that is shaping it, with no Withdraw', () => {
    const html = draw(area({ shaping: { ...waiting, state: 'under_way', place: null, issueKey: 'AER-9' } }));

    expect(html).toMatch(/<a[^>]*href="\/issues\/AER-9"[^>]*>AER-9<\/a> is shaping it/);
    expect(html).not.toContain('Withdraw');
  });

  it('offers no Withdraw to a reader who may not shape the areas', () => {
    const html = draw(area({ shaping: waiting }), false);

    expect(html).toContain('Waiting to be shaped, 2nd in line');
    expect(html).not.toContain('Withdraw');
  });
});
