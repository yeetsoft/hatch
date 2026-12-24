import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { ShapeNextLevelsView } from './ShapeNextLevelsDialog';
import type { AreaShapeOutcome, ReadinessArea, ReadinessProject } from '../types';

vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

const area = (id: number, name: string, over: Partial<ReadinessArea> = {}): ReadinessArea => ({
  id,
  projectId: 1,
  parentId: null,
  name,
  summary: null,
  level: 3,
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

const aerial: ReadinessProject = {
  id: 1,
  key: 'AER',
  name: 'Aerial',
  areas: [area(10, 'Alerts'), area(11, 'Email', { parentId: 10, level: 9 }), area(20, 'Platform', { level: null })],
  shaping: { dailyLimit: 1, filedInDay: 0, waiting: 0, nextMayFileAt: null },
};
const other: ReadinessProject = { id: 2, key: 'EMP', name: 'Empty', areas: [] };

const noop = () => {};

const view = (over: { projects?: ReadinessProject[]; ticked?: number[]; refusal?: string; outcomes?: AreaShapeOutcome[] } = {}) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <ShapeNextLevelsView
        projects={over.projects ?? [aerial]}
        project={aerial}
        ticked={new Set(over.ticked ?? [])}
        busy={false}
        refusal={over.refusal ?? null}
        outcomes={over.outcomes ?? null}
        scopeKeys={[]}
        onProject={noop}
        onTick={noop}
        onAsk={noop}
        onClose={noop}
      />
    </MemoryRouter>,
  );

/** The tick box of the area with this name, with its attributes. */
const box = (html: string, name: string) =>
  new RegExp(`<input([^>]*)/><span class="hatch-readiness-shape-next__text"><span>${name}<`).exec(html)![1];

/** The press that asks, with its attributes. */
const press = (html: string) => /<button([^>]*)>Shape the next levels<\/button>/.exec(html)![1];

describe('ShapeNextLevelsView', () => {
  it('says why an area cannot be asked for, and leaves its box unticked and off', () => {
    const html = view({ ticked: [10, 11, 20] });

    expect(box(html, 'Alerts')).toContain('checked');
    expect(box(html, 'Alerts')).not.toContain('disabled');
    for (const name of ['Email', 'Platform']) {
      expect(box(html, name)).toContain('disabled');
      expect(box(html, name)).not.toContain('checked');
    }
    expect(html).toContain('drafts start above TRL 3');
    expect(html).toContain('already at TRL 9');
    expect(html).toContain('a heading, no level of its own');
  });

  it('has no line and no press with nothing ticked', () => {
    const html = view();

    expect(html).not.toContain('shaping ticket');
    expect(press(html)).toContain('disabled=""');
  });

  it('says what the press will do, and keeps it where the server refused', () => {
    const html = view({ ticked: [10], refusal: 'AER has no shaping playbook row' });

    expect(html).toContain('Files 1 shaping ticket now.');
    expect(html).toContain('AER has no shaping playbook row');
    expect(press(html)).not.toContain('disabled=""');
    expect(box(html, 'Alerts')).toContain('checked');
  });

  it('asks which project only where there is more than one', () => {
    expect(view()).not.toContain('Project to shape');
    expect(view({ projects: [aerial, other] })).toContain('Project to shape');
  });

  it('says what was done, with a link to each ticket, in place of the choices', () => {
    const html = view({
      outcomes: [
        { areaId: 10, outcome: 'filed', issueKey: 'AER-12' },
        { areaId: 11, outcome: 'waiting', sentence: 'the day is full' },
        { areaId: 20, outcome: 'refused', sentence: 'Platform is a heading' },
      ],
    });

    expect(html).toContain('href="/issues/AER-12"');
    expect(html).toContain('the day is full');
    expect(html).toContain('Platform: Platform is a heading');
    expect(html).not.toContain('type="checkbox"');
    expect(html).toContain('>Done</button>');
  });
});
