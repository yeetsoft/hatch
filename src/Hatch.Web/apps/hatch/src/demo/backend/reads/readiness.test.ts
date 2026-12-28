import { describe, expect, it } from 'vitest';
import type { ProjectEvent, ReadinessAreaList, ReadinessAreaPage, ReadinessRead, SavedReadinessViews } from '../../../types';
import { lookOf } from '../../../lib/readiness';
import { sentenceText } from '../../../lib/readinessSentence';
import { dispatch } from '../router';
import { routes } from '../routes';
import { blankState, readFrom } from './smallState';

const state = () => ({ ...blankState(), project: { ...blankState().project, id: 1, key: 'CAFE', name: 'Comet Café' } });

describe('GET /api/readiness', () => {
  it('answers the scale, its four stages and the sample project\'s areas', async () => {
    const { body } = await readFrom<ReadinessRead>(state(), '/api/readiness');
    expect(body.levels.map((l) => l.level)).toEqual([0, 1, 2, 3, 4, 5, 6, 7, 8, 9]);
    expect(body.stages.map((s) => s.name)).toEqual(['Concept', 'Prototype', 'Beta', 'Live']);
    expect(body.projects.map((p) => p.key)).toEqual(['CAFE']);
    expect(body.projects[0].areas.length).toBeGreaterThanOrEqual(8);
  });

  it('gives the project its shaping pace, with one area waiting', async () => {
    const { body } = await readFrom<ReadinessRead>(state(), '/api/readiness');
    const [project] = body.projects;
    const waiting = project.areas.filter((a) => a.shaping?.state === 'waiting');

    expect(waiting.map((a) => a.name)).toEqual(['Menus']);
    expect(project.shaping).toEqual({ dailyLimit: 5, filedInDay: 0, waiting: waiting.length, nextMayFileAt: null });
  });

  it('carries no ladder, and names each area\'s stage in the house word, a heading\'s not at all', async () => {
    const { body } = await readFrom<ReadinessRead>(state(), '/api/readiness');
    expect(body.projects[0].ladder).toBeNull();
    for (const a of body.projects[0].areas) expect(a.stageName).toBe(a.levelStage);
    expect(body.projects[0].areas.find((a) => a.level === null)!.stageName).toBeNull();
  });

  it('draws all five looks, one area under another and one heading', async () => {
    const { body } = await readFrom<ReadinessRead>(state(), '/api/readiness');
    const areas = body.projects[0].areas;
    const looks = new Set(areas.flatMap((a) => a.capabilities.map(lookOf)));
    expect([...looks].sort()).toEqual(['delivered', 'in-progress', 'not-started', 'stopped', 'waiting']);
    expect(areas.some((a) => a.parentId !== null)).toBe(true);
    expect(areas.filter((a) => a.level === null)).toHaveLength(1);
  });

  it('marks the drafts of one area, above the lowest capability that does not hold, and counts them on its row', async () => {
    const { body } = await readFrom<ReadinessRead>(state(), '/api/readiness');
    const areas = body.projects[0].areas;
    const drafts = areas.flatMap((a) => a.capabilities.filter((c) => c.draft).map((c) => [a.name, c.level, c.state]));
    expect(drafts).toEqual([
      ['Paying with a credit', 6, 'not_checked'],
      ['Paying with a credit', 6, 'not_checked'],
      ['Paying with a credit', 7, 'not_checked'],
    ]);
    expect(areas.find((a) => a.name === 'Paying with a credit')!.level).toBe(4);

    const { body: list } = await readFrom<ReadinessAreaList>(state(), '/api/readiness/areas');
    const withDrafts = list.rows.filter((r) => r.drafts !== undefined);
    expect(withDrafts.map((r) => [r.name, r.drafts])).toEqual([
      [
        'Paying with a credit',
        [
          { level: 6, count: 2 },
          { level: 7, count: 1 },
        ],
      ],
    ]);
  });

  it('reads each sentence as the design writes it', async () => {
    const { body } = await readFrom<ReadinessRead>(state(), '/api/readiness');
    const sentence = (name: string) => sentenceText(body.projects[0].areas.find((a) => a.name === name)!);
    expect(sentence('Ordering')).toBe(
      'To TRL 6: Orders hold up at a full lunch rush is being built; Allergens show on each drink does not hold yet.',
    );
    expect(sentence('Menus')).toMatch(/^To TRL 7: The seasonal swap runs on its own stopped holding on \d+ \w+\.$/);
    expect(sentence('Paying with a credit')).toBe(
      'To TRL 5: A real credit is taken off waits on a person; A refund returns the credit could not be told.',
    );
    expect(sentence('Accessibility')).toBe('Nothing is left to prove.');
    expect(sentence('Loyalty stamps')).toBe('Nothing is written yet.');
    expect(sentence('Station operations')).toBeNull();
  });

  it('reads from seven days back with no since, with one area risen, one fallen and a heading that has neither', async () => {
    const { body } = await readFrom<ReadinessRead>(state(), '/api/readiness');
    const byName = new Map(body.projects[0].areas.map((a) => [a.name, a]));

    expect(body.basis).toBe('week');
    expect(Date.parse(body.readAt) - Date.parse(body.since)).toBe(7 * 86_400_000);
    expect(byName.get('Ordering')).toMatchObject({ level: 5, levelThen: 4 });
    expect(byName.get('Menus')).toMatchObject({ level: 6, levelThen: 7 });
    expect(byName.get('Ordering')!.movedAt).not.toBeNull();
    expect(byName.get('Accessibility')).toMatchObject({ levelThen: 9, movedAt: null });
    expect(byName.get('Station operations')).toMatchObject({ levelThen: null, movedAt: null });
  });

  it('echoes a given since, and counts nothing as moved that moved before it', async () => {
    const since = new Date(state().now.getTime() - 86_400_000).toISOString();
    const { body } = await readFrom<ReadinessRead>(state(), `/api/readiness?since=${since}`);

    expect(body.basis).toBe('given');
    expect(body.since).toBe(since);
    expect(body.projects[0].areas.every((a) => a.movedAt === null && a.levelThen === a.level)).toBe(true);
  });

  it('answers no areas for a project the sample does not hold', async () => {
    const { body } = await readFrom<ReadinessRead>(state(), '/api/readiness?projectId=99');
    expect(body.projects).toEqual([]);
  });
});

describe('GET /api/areas/:id/events', () => {
  it('answers Ordering\'s events newest first, with a capability added, judged, renamed and added', async () => {
    const { body: read } = await readFrom<ReadinessRead>(state(), '/api/readiness');
    const ordering = read.projects[0].areas.find((a) => a.name === 'Ordering')!;

    const { body: events } = await readFrom<ProjectEvent[]>(state(), `/api/areas/${ordering.id}/events`);
    expect(events.map((e) => e.kind)).toEqual(['capability_judged', 'capability_added', 'level_changed', 'area_renamed', 'area_added']);
    expect(events.every((e) => e.areaId === ordering.id)).toBe(true);
    expect(new Date(events[0].at).getTime()).toBeGreaterThan(new Date(events[1].at).getTime());
  });

  it('names the capability the events route points at from the read', async () => {
    const { body: read } = await readFrom<ReadinessRead>(state(), '/api/readiness');
    const ordering = read.projects[0].areas.find((a) => a.name === 'Ordering')!;
    const rush = ordering.capabilities.find((c) => c.shortName === 'Orders hold up at a full lunch rush')!;

    const { body: events } = await readFrom<ProjectEvent[]>(state(), `/api/areas/${ordering.id}/events`);
    const added = events.find((e) => e.kind === 'capability_added')!;
    expect(added.capabilityId).toBe(rush.id);
  });

  it('answers at least one event for every other sample area', async () => {
    const { body: read } = await readFrom<ReadinessRead>(state(), '/api/readiness');
    for (const area of read.projects[0].areas.filter((a) => a.name !== 'Ordering')) {
      const { body: events } = await readFrom<ProjectEvent[]>(state(), `/api/areas/${area.id}/events`);
      expect(events.length).toBeGreaterThan(0);
    }
  });

  it('gives one area a goal unmet, one past its date and one met, dated from the sample\'s today', async () => {
    const { body } = await readFrom<ReadinessRead>(state(), '/api/readiness');
    const goals = body.projects[0].areas.filter((a) => a.goal);
    const byName = new Map(goals.map((a) => [a.name, a.goal!]));
    const today = body.readAt.slice(0, 10);

    expect([...byName.keys()].sort()).toEqual(['Barista screen', 'Menus', 'Ordering']);
    expect(byName.get('Ordering')).toMatchObject({ level: 6, met: false, pastDate: false, nothingWritten: false });
    expect(byName.get('Ordering')!.by! > today).toBe(true);
    expect(byName.get('Menus')).toMatchObject({ level: 8, met: false, pastDate: true, nothingWritten: true });
    expect(byName.get('Menus')!.by! < today).toBe(true);
    expect(byName.get('Barista screen')).toMatchObject({ met: true, pastDate: false, gap: [] });
    expect(body.projects[0].areas.filter((a) => !a.goal && a.level !== null).length).toBeGreaterThan(0);
  });

  it('works the gap out as the server does: what does not hold, above the level and up to the goal, by level', async () => {
    const { body } = await readFrom<ReadinessRead>(state(), '/api/readiness');
    const area = (name: string) => body.projects[0].areas.find((a) => a.name === name)!;

    expect(area('Ordering').goal!.gap.map((g) => [g.shortName, g.level, g.state])).toEqual([
      ['Orders hold up at a full lunch rush', 6, 'not_checked'],
      ['Allergens show on each drink', 6, 'does_not_hold'],
    ]);
    expect(area('Menus').goal!.gap.map((g) => g.shortName)).toEqual(['The seasonal swap runs on its own']);
    for (const a of body.projects[0].areas) {
      expect(a.goal === null || a.goal !== undefined).toBe(true);
      if (a.level === null) expect(a.goal).toBeNull();
    }
  });
});

describe('GET /api/readiness/areas', () => {
  it('answers a row for each area of the chart, in its order, a page at a time', async () => {
    const { body: chart } = await readFrom<ReadinessRead>(state(), '/api/readiness');
    const names = chart.projects[0].areas.map((a) => a.name);

    const { body: first } = await readFrom<ReadinessAreaList>(state(), '/api/readiness/areas?offset=0&limit=3');
    expect(first.total).toBe(names.length);
    expect(first.rows.map((r) => r.name)).toEqual(names.slice(0, 3));

    const { body: rest } = await readFrom<ReadinessAreaList>(state(), '/api/readiness/areas?offset=3&limit=200');
    expect(rest.rows.map((r) => r.name)).toEqual(names.slice(3));
  });

  it('lists the sample project by id and key, and no project where the page holds no row', async () => {
    const { body } = await readFrom<ReadinessAreaList>(state(), '/api/readiness/areas?offset=0&limit=3');
    expect(body.projects).toEqual([{ id: 1, key: 'CAFE' }]);

    const { body: none } = await readFrom<ReadinessAreaList>(state(), '/api/readiness/areas?projectId=99&offset=0&limit=200');
    expect(none.projects).toEqual([]);
  });

  it('marks the heading, what waits on a person, and nothing for a project that is not the sample\'s', async () => {
    const { body } = await readFrom<ReadinessAreaList>(state(), '/api/readiness/areas?offset=0&limit=200');
    expect(body.rows.filter((r) => r.heading).map((r) => r.name)).toEqual(['Station operations']);
    expect(body.rows.find((r) => r.name === 'Menus')!.waitsOn?.who).toBe('person');

    const { body: none } = await readFrom<ReadinessAreaList>(state(), '/api/readiness/areas?projectId=99&offset=0&limit=200');
    expect(none).toMatchObject({ total: 0, rows: [] });
  });

  const rowsOf = async (query: string) =>
    (await readFrom<ReadinessAreaList>(state(), `/api/readiness/areas?offset=0&limit=200&${query}`)).body;

  it('narrows by filters that hold together and by a search of name or path', async () => {
    const all = await rowsOf('');
    const waiting = await rowsOf('filter=waiting-on-person');
    expect(waiting.rows.map((r) => r.name)).toEqual(all.rows.filter((r) => r.waitsOn).map((r) => r.name));
    expect(waiting.total).toBe(waiting.rows.length);
    expect((await rowsOf('filter=waiting-on-person&filter=climbing')).rows).toEqual([]);

    const under = all.rows.find((r) => r.path?.length)!;
    const found = await rowsOf(`search=${encodeURIComponent(under.path![0].toUpperCase())}`);
    expect(found.rows.map((r) => r.name)).toContain(under.name);
  });

  it('orders by level both ways, a row with none last', async () => {
    for (const desc of [false, true]) {
      const levels = (await rowsOf(`order=level&desc=${desc}`)).rows.map((r) => r.level);
      const numbered = levels.filter((l): l is number => l !== undefined);
      expect(numbered).toEqual([...numbered].sort((a, b) => (desc ? b - a : a - b)));
      expect(levels.slice(numbered.length).every((l) => l === undefined)).toBe(true);
    }
  });

  it('refuses what the server refuses', async () => {
    for (const query of ['filter=nope', 'filter=much-used-at-rest', 'order=size']) {
      const res = await readFrom<{ error: string }>(state(), `/api/readiness/areas?${query}`);
      expect(res.status, query).toBe(400);
    }
  });
});

describe('the demo\u2019s saved views', () => {
  const held = state();
  const send = async (method: string, path: string, body: unknown = null) => {
    const res = dispatch(routes, method, path, new URLSearchParams(), held, body);
    const json: SavedReadinessViews = await res.json();
    return { status: res.status, json };
  };
  const ROOT = '/api/me/readiness-views';

  it('saves, renames, opens at and removes one', async () => {
    expect((await send('GET', ROOT)).json).toEqual({ views: [], opens: null });

    const added = (await send('POST', ROOT, { name: ' Climbs ', query: 'filter=climbing&desc=true' })).json;
    const [view] = added.views;
    expect(view).toMatchObject({ name: 'Climbs', query: 'filter=climbing&desc=true' });
    expect((await send('POST', ROOT, { name: 'climbs', query: '' })).status).toBe(409);

    expect((await send('PATCH', `${ROOT}/${view.id}`, { name: 'Up' })).json.views[0].name).toBe('Up');
    expect((await send('PUT', `${ROOT}/opens`, { open: `saved:${view.id}` })).json.opens).toBe(`saved:${view.id}`);
    expect((await send('PUT', `${ROOT}/opens`, { open: 'saved:nobody' })).status).toBe(400);
    expect((await send('DELETE', `${ROOT}/${view.id}`)).json).toEqual({ views: [], opens: null });
  });
});

describe('GET /api/readiness/areas/:id', () => {
  it('answers one area with its project and the names above it', async () => {
    const { body: chart } = await readFrom<ReadinessRead>(state(), '/api/readiness');
    const screen = chart.projects[0].areas.find((a) => a.name === 'Barista screen')!;

    const { body } = await readFrom<ReadinessAreaPage>(state(), `/api/readiness/areas/${screen.id}`);
    expect(body.area).toEqual(screen);
    expect(body.path).toEqual(['Ordering']);
    expect(body.project.areas).toHaveLength(chart.projects[0].areas.length);
    expect(body.levels).toEqual(chart.levels);
  });

  it('answers 404 for an area the sample does not hold', async () => {
    const { status } = await readFrom(state(), '/api/readiness/areas/999');
    expect(status).toBe(404);
  });

  it('answers no number for any area', async () => {
    const { body } = await readFrom(state(), '/api/areas/1/numbers');
    expect(body).toEqual([]);
  });
});
