import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { DndContext } from '@dnd-kit/core';
import { MemoryRouter } from 'react-router-dom';
import { ParkingLot, PhoneParkingLot } from './ParkingLot';
import type { Lot } from '../lib/parkingLot';
import type { LineageCard } from '../lib/lineage';
import type { Status } from '../types';

// The card reaches clientLogger, which reads `window` as it loads; there is no jsdom here.
vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

const status = (id: number, name: string) => ({ id, name, color: '#6b7280' }) as Status;

const card = {
  key: 'AER-1',
  projectKey: 'AER',
  type: 'task',
  title: 'A parked task',
  statusId: 1,
  parentKey: null,
  readyAt: null,
  dueAt: null,
  openQuestions: 0,
  assignee: null,
  claim: null,
  priority: 'paused',
  projectPriority: 'normal',
  preApproval: 'none',
  localModel: 'none',
  humanWork: 'agent',
  depth: 0,
} as unknown as LineageCard;

const lot: Lot = {
  count: 3,
  where: [{ statusId: 1, name: 'Draft', count: 3 }],
  everything: false,
  cells: [
    { status: status(1, 'Draft'), track: 0, cards: [card], unloaded: 2, total: 3 },
    { status: status(2, 'To Do'), track: 1, cards: [], unloaded: 0, total: 0 },
  ],
};

const draw = (open: boolean, over: Partial<Lot> = {}) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <DndContext>
        <ParkingLot
          lot={{ ...lot, ...over }}
          open={open}
          onToggle={() => {}}
          filtering={false}
          found={null}
          onPeek={() => {}}
          projectsByKey={new Map()}
          showProjectMark={false}
          statuses={[]}
          stories={new Map()}
          collapsedEpics={new Set()}
          onToggleEpic={() => {}}
          awaiting={new Set()}
          trimmedByEpic={new Map()}
          onShowAll={() => {}}
        />
      </DndContext>
    </MemoryRouter>,
  );

const drawPhone = (open: boolean, over: Partial<Lot> = {}) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <DndContext>
        <PhoneParkingLot
          lot={{ ...lot, ...over }}
          open={open}
          onToggle={() => {}}
          filtering={false}
          found={null}
          onPeek={() => {}}
          projectsByKey={new Map()}
          showProjectMark={false}
          statuses={[]}
          stories={new Map()}
          collapsedEpics={new Set()}
          onToggleEpic={() => {}}
          awaiting={new Set()}
          trimmedByEpic={new Map()}
          onShowAll={() => {}}
        />
      </DndContext>
    </MemoryRouter>,
  );

describe('PhoneParkingLot', () => {
  it('draws a closed section with its name and count alone, and no dot', () => {
    const html = drawPhone(false);
    expect(html).toMatch(/^<details class="hatch-lot-section"><summary class="hatch-column-head">/);
    expect(html).toContain('Parking Lot');
    expect(html).toContain('3 parked');
    expect(html).not.toContain('hatch-status-dot');
    expect(html).not.toContain('Nothing here is worked');
    expect(html).not.toContain('AER-1');
  });

  it('groups its cards under the column that has any', () => {
    const html = drawPhone(true);
    expect(html).toContain('open=""');
    expect(html.match(/class="hatch-lot-group"/g)).toHaveLength(1);
    expect(html).toContain('aria-label="Parked in Draft"');
    expect(html).not.toContain('Parked in To Do');
    expect(html).toContain('hatch-status-dot');
    expect(html).toContain('<span class="hatch-lot-group-name">Draft</span><span class="hatch-lot-group-count">3</span>');
    expect(html).toContain('href="/issues/AER-1"');
    expect(html).not.toContain('role="button"');
    expect(html).toContain('Show all 3');
    expect(html.indexOf('</summary>')).toBeLessThan(html.indexOf('hatch-status-dot'));
  });
});

describe('ParkingLot', () => {
  it('draws the strip alone while closed', () => {
    const html = draw(false);
    expect(html).toContain('aria-expanded="false"');
    expect(html).toContain('Parking Lot');
    expect(html).toContain('3 parked');
    expect(html).toContain('Draft 3');
    expect(html).toContain('Nothing here is worked, counted or timed');
    expect(html).not.toContain('hatch-lot-cell"');
    expect(html).not.toContain('AER-1');
  });

  it('names the wrapper its button controls, open or closed', () => {
    for (const html of [draw(false), draw(true)]) {
      const id = /aria-controls="([^"]+)"/.exec(html)![1];
      expect(html).toContain(`id="${id}" class="hatch-lot-cells"`);
    }
  });

  it('draws a cell under each column, in its own track', () => {
    const html = draw(true);
    expect(html).toContain('aria-expanded="true"');
    expect(html).toContain('aria-label="Parked in Draft"');
    expect(html).toContain('grid-column:2');
    expect(html).toContain('hatch-lot-cell--empty');
    expect(html).toContain('Show all 3');
  });

  it('draws a card that cannot be lifted', () => {
    const html = draw(true);
    expect(html).toContain('href="/issues/AER-1"');
    expect(html).not.toContain('aria-roledescription');
    expect(html).not.toContain('role="button"');
  });

  it('says so when nothing matches, or everything is parked', () => {
    expect(draw(false, { count: 0, where: [] })).toContain('none match the filter');
    expect(draw(false, { everything: true })).toContain('Everything in view is parked');
  });
});
