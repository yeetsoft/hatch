import { afterEach, describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { AmbitionProgressSection } from './AmbitionProgressSection';
import type { AmbitionProgress, Issue, Status } from '../types';

const status = (id: number, sortOrder: number, opts: Partial<Status> = {}): Status =>
  ({
    id,
    name: `status-${id}`,
    sortOrder,
    isTerminal: false,
    isDeferred: false,
    isImplementation: false,
    isProtected: false,
    ...opts,
  }) as Status;

const BACKLOG = status(1, 10);
const BUILDING = status(2, 20, { isImplementation: true });
const SHIPPED = status(3, 30, { isTerminal: true });
const SHELF = status(4, 40, { isDeferred: true });
const STATUSES = [BACKLOG, BUILDING, SHIPPED, SHELF];

const issue = (over: Partial<Issue> = {}): Issue =>
  ({ key: 'AER-1', projectKey: 'AER', type: 'ambition', title: 'Tickets', statusId: BUILDING.id, ...over }) as Issue;

const progress = (over: Partial<AmbitionProgress> = {}): AmbitionProgress =>
  ({
    key: 'AER-1',
    from: '2026-11-16T12:00:00Z',
    to: '2026-11-30T12:00:00Z',
    now: {
      scope: 4,
      delivered: 3,
      remaining: 1,
      paceSinceStart: 0.1,
      paceRecent: 0.1,
      likely: { from: '2026-12-09T12:00:00Z', to: '2026-12-12T12:00:00Z', basis: 'both' },
      reason: null,
      needs: null,
    },
    moved: { kind: 'sooner', days: -12 },
    because: [{ day: '2026-11-21', added: 2, removed: 0 }],
    startedAt: '2026-11-01T12:00:00Z',
    deliveries: [{ day: '2026-11-10', count: 3, capabilities: [], landed: [] }],
    scopeSteps: [{ at: '2026-11-01T12:00:00Z', scope: 4 }],
    openEpics: [],
    capabilities: [],
    ...over,
  }) as AmbitionProgress;

const render = (over: Partial<React.ComponentProps<typeof AmbitionProgressSection>> = {}) =>
  renderToStaticMarkup(
    <AmbitionProgressSection issue={issue()} statuses={STATUSES} progress={progress()} error={null} {...over} />,
  );

describe('AmbitionProgressSection', () => {
  it('draws the chip and the line, titled Progress', () => {
    const html = render();

    expect(html).toContain('Progress');
    expect(html).toContain('12 days sooner');
    expect(html).toContain('Likely done 9 – 12 Dec, at the pace so far');
    expect(html).toContain('hatch-ambition-progress');
  });

  it('leaves the chip to a screen reader, and describes it by its tooltip', () => {
    const html = render();

    /* The row alone: the chart under it names itself as pictures. */
    expect(html.slice(0, html.indexOf('hatch-ambition-chart'))).not.toContain('role="img"');
    expect(html).not.toMatch(/hatch-ambition-chip"[^>]*aria-hidden/);
    expect(html).toContain('tabindex="0"');
  });

  it('draws a switch between the row and the chart, which a first visit shows', () => {
    const html = render();

    expect(html).toContain('role="group" aria-label="Progress view"');
    expect(html).toMatch(/aria-pressed="true">Over time</);
    expect(html).toMatch(/aria-pressed="false">By stage</);
    expect(html.indexOf('Progress view')).toBeGreaterThan(html.indexOf('hatch-ambition-progress__line'));
    expect(html.indexOf('hatch-ambition-chart')).toBeGreaterThan(html.indexOf('Progress view'));
    expect(html).not.toContain('hatch-capability-stages');
  });

  describe('written for the reader Report mode remembers', () => {
    afterEach(() => vi.unstubAllGlobals());

    const remembering = (reader: string | null, view: string | null = 'stage') => {
      const stored: Record<string, string | null> = {
        'hatch.report.reader': reader,
        'hatch.ambition.progress.view': view,
      };
      vi.stubGlobal('window', { localStorage: { getItem: (key: string) => stored[key] ?? null } });
    };

    const withStages = () =>
      render({
        progress: progress({
          capabilities: [
            {
              id: 1,
              position: 1,
              shortName: 'Part',
              statement: 'Part works',
              stage: 'planned',
              state: 'waiting',
              waitsOnPerson: true,
              epicKeys: [],
            },
          ],
        } as Partial<AmbitionProgress>),
      });

    it('speaks the board’s words to the team', () => {
      remembering('team');
      const html = withStages();

      expect(html).toContain('Carved');
      expect(html).toContain('Holds');
      expect(html).toContain('Waiting on a person');
      expect(html).not.toContain('Waiting on a decision');
    });

    it.each([
      ['client', 'client'],
      ['nothing', null],
      ['garbage', 'someone else'],
    ])('speaks the client’s words where %s is remembered', (_name, stored) => {
      remembering(stored);
      const html = withStages();

      expect(html).toContain('Planned');
      expect(html).toContain('Delivered');
      expect(html).toContain('Waiting on a decision');
      expect(html).not.toContain('Carved');
      expect(html).not.toContain('Holds');
    });

    it('words the line and the chart the same way, over time', () => {
      remembering('team', null);
      const html = render({ progress: progress({ now: { ...progress().now, likely: null, reason: 'no-pace' } }) });

      expect(html).toContain('Nothing came to hold lately, so there is no forecast');
      expect(html).toContain('3 of 4 capabilities hold.');
      expect(html).toContain('>Hold</li>');
    });

    it('draws no switch of its own for it: only the Progress view switch', () => {
      remembering('team');
      const html = withStages();

      expect(html.match(/role="group"/g)).toHaveLength(1);
      expect(html).toContain('aria-label="Progress view"');
      expect(html).not.toContain('Written for');
    });
  });

  describe('left on the stage view', () => {
    afterEach(() => vi.unstubAllGlobals());

    it('draws the columns and no chart, under the same chip and line', () => {
      vi.stubGlobal('window', { localStorage: { getItem: () => 'stage' } });
      const html = render();

      expect(html).toMatch(/aria-pressed="true">By stage</);
      expect(html).toContain('hatch-capability-stages');
      expect(html).not.toContain('hatch-ambition-chart');
      expect(html).toContain('12 days sooner');
      expect(html).toContain('Likely done 9 – 12 Dec, at the pace so far');
    });
  });

  it('draws the chart under the row, with its sentence', () => {
    const html = render();

    expect(html.indexOf('hatch-ambition-chart')).toBeGreaterThan(html.indexOf('hatch-ambition-progress__line'));
    expect(html).toContain(
      'aria-label="3 of 4 capabilities are delivered. Likely done 9 – 12 Dec, at the pace so far."',
    );
  });

  it('keeps its own storage key and the shared section class', () => {
    expect(render()).toContain('hatch-ambition-section');
  });

  it('is drawn on the implementation column, right of it, and in a terminal one', () => {
    for (const s of [BUILDING, SHIPPED]) expect(render({ issue: issue({ statusId: s.id }) })).toContain('Progress');
  });

  it('is not drawn left of the implementation column, or in a deferred one', () => {
    for (const s of [BACKLOG, SHELF]) expect(render({ issue: issue({ statusId: s.id }) })).toBe('');
  });

  it('is not drawn off an ambition', () => {
    expect(render({ issue: issue({ type: 'epic' }) })).toBe('');
  });

  it('says it is loading while the read is on its way', () => {
    const html = render({ progress: null });

    expect(html).toContain('Loading…');
    expect(html).not.toContain('hatch-ambition-progress"');
    expect(html).not.toContain('Progress view');
    expect(html).not.toContain('hatch-ambition-chart');
  });

  it('says the read failed, and nothing else', () => {
    const html = render({ progress: null, error: 'It did not load' });

    expect(html).toContain('text-danger');
    expect(html).toContain('It did not load');
    expect(html).not.toContain('Loading…');
    expect(html).not.toContain('hatch-ambition-chart');
    expect(html).not.toContain('Progress view');
  });

  it('says why there is no range', () => {
    const html = render({
      progress: progress({
        moved: null,
        now: { ...progress().now, likely: null, reason: 'too-early', needs: 2 },
      }),
    });

    expect(html).toContain('Too early to say');
    expect(html).toContain('2 more capabilities must be delivered before there is a forecast');
  });

  it('says complete where every capability is delivered', () => {
    const html = render({
      progress: progress({ moved: null, now: { ...progress().now, likely: null, reason: 'complete', needs: null } }),
    });

    expect(html).toContain('Complete');
    expect(html).toContain('Every capability is delivered');
  });
});
