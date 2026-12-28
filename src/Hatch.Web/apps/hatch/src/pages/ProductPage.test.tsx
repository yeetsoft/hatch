import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it } from 'vitest';
import { NothingHere, ProductBody } from './ProductPage';
import type { ReadinessArea, ReadinessAreaPage } from '../types';

const NOW = new Date('2031-03-29T12:00:00Z');

const area: ReadinessArea = {
  id: 7,
  projectId: 1,
  parentId: 3,
  name: 'Email alerts',
  summary: null,
  level: 2,
  levelName: 'Concept',
  levelStage: 'Concept',
  stops: null,
  capabilities: [],
  levelThen: 2,
  movedAt: null,
  note: 'Waiting on the sender.',
  noteBy: 'maya',
  noteAt: '2031-03-28T09:00:00Z',
  noteStale: false,
  numbers: [],
};

const page: ReadinessAreaPage = {
  readAt: NOW.toISOString(),
  levels: [{ level: 2, name: 'Concept', stage: 'Concept', meaning: 'Written down.', proof: '' }],
  stages: [],
  area,
  project: { id: 1, key: 'AER', name: 'Aerial', areas: [area] },
  path: ['Alerts'],
};

const draw = (tab: string, canShape: boolean, read: ReadinessAreaPage = page) =>
  renderToStaticMarkup(
    <MemoryRouter initialEntries={[`/readiness/products/7${tab}`]}>
      <ProductBody page={read} now={NOW} offsetMinutes={0} scopeKeys={[]} canShape={canShape} onChanged={() => {}} />
    </MemoryRouter>,
  );

describe('ProductBody', () => {
  it('heads the page with the area, its path and the ways out', () => {
    const html = draw('', false);
    expect(html).toContain('Email alerts');
    expect(html).toContain('Aerial \u203a Alerts');
    expect(html).toContain('href="/portfolio?view=report&amp;area=7"');
    expect(html).toContain('href="/board?scope=AER"');
  });

  it('opens on Overview with the level, the goal and the note', () => {
    const html = draw('', false);
    expect(html).toContain('TRL 2');
    expect(html).toContain('Written down.');
    expect(html).toContain('maya, ');
    expect(html).not.toContain('Where it came from');
  });

  it('gives a person the presses and a key\u2019s browser none', () => {
    expect(draw('', true)).toContain('aria-label="Rename: Email alerts"');
    expect(draw('', true)).toContain('aria-label="Set a goal: Email alerts"');
    expect(draw('', false)).not.toContain('aria-label="Rename: Email alerts"');
    expect(draw('', false)).not.toContain('aria-label="Set a goal: Email alerts"');
  });

  it('draws the pitch and links each seed it drew on', () => {
    const pitch = {
      id: 40,
      title: 'Tell people by mail',
      source: 'maya',
      sourceKind: 'person' as const,
      filedByKey: false,
      state: 'filed' as const,
      drewOn: [{ id: 41, title: 'A nightly digest', source: 'ci', state: 'waiting' as const, issueKey: null }],
    } as NonNullable<ReadinessAreaPage['pitch']>;
    const html = draw('', false, { ...page, pitch });
    expect(html).toContain('href="/portfolio?filter=has-proposal&amp;pitch=40"');
    expect(html).toContain('Filed');
    expect(html).toContain('href="/portfolio?filter=has-proposal&amp;pitch=41"');
  });

  it('draws the cost by level with its total and the unpriced sessions', () => {
    const cost = { spentUsd: 4.5, unpricedSessions: 2, byLevel: [{ level: 2, spentUsd: 4.5, unpricedSessions: 2 }] };
    const html = draw('?tab=cost', false, { ...page, area: { ...area, cost } });
    expect(html).toContain('2 Concept');
    expect(html).toContain('Total');
    expect(html).toContain('The total leaves out 2 unpriced sessions.');
  });

  it('says so where nothing has been posted or spent', () => {
    expect(draw('?tab=cost', false)).toContain('No session has worked on it yet.');
  });
});

describe('NothingHere', () => {
  it('is the page\u2019s not-found, with the way back', () => {
    const html = renderToStaticMarkup(
      <MemoryRouter>
        <NothingHere scopeKeys={['AER']} />
      </MemoryRouter>,
    );
    expect(html).toContain('Nothing here');
    expect(html).toContain('href="/portfolio?scope=AER"');
  });
});
