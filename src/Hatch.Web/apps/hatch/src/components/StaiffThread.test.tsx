import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it } from 'vitest';
import { StaiffSettings } from './StaiffSettings';
import { StaiffThread } from './StaiffThread';
import type { Part, PartThread } from '../types';

const NOW = new Date('2026-12-24T12:00:00Z');
const BAD = '<img src=x onerror=alert(1)>';

const thread = (over: Partial<PartThread> = {}): PartThread => ({
  id: 1,
  ticket: 'HA-1',
  thing: null,
  watching: `watching ${BAD}`,
  expects: 'it merges',
  lookAt: '2026-12-24T12:30:00Z',
  correctedBy: null,
  correctedAt: null,
  closedAt: null,
  ...over,
});

const part: Part = {
  name: 'board', runner: 'main-runner', glanceModel: 'haiku', lookModel: 'sonnet', gapMinutes: 15, passesPerDay: 48,
  askedAt: null, askedBy: null, lastPass: null, openPass: null, lastLookAt: null, state: null,
};

const draw = (node: React.ReactElement): string => renderToStaticMarkup(<MemoryRouter>{node}</MemoryRouter>);

describe('a thread of the notebook', () => {
  it('has Edit and Delete while it is open', () => {
    const out = draw(<StaiffThread thread={thread()} now={NOW} reload={() => {}} />);
    expect(out).toContain('>Edit<');
    expect(out).toContain('>Delete<');
  });

  it('has no button once it is closed, and draws its words as text', () => {
    const out = draw(<StaiffThread thread={thread({ closedAt: '2026-12-24T11:00:00Z' })} now={NOW} reload={() => {}} />);
    expect(out).not.toContain('<button');
    expect(out).not.toContain('<img');
    expect(out).toContain('&lt;img');
  });

  it('says who corrected it', () => {
    const out = draw(<StaiffThread thread={thread({ correctedBy: 'Ada' })} now={NOW} reload={() => {}} />);
    expect(out).toContain('Corrected by Ada');
  });
});

describe('the settings', () => {
  it('are text with no input, select or button for a caller who cannot write', () => {
    const out = draw(<StaiffSettings part={part} editable={false} reload={() => {}} />);
    expect(out).toContain('Runner: main-runner');
    expect(out).toContain('Most passes in a day: 48');
    for (const tag of ['<input', '<select', '<button']) expect(out).not.toContain(tag);
  });

  it('are a form for one who can', () => {
    const out = draw(<StaiffSettings part={part} editable reload={() => {}} />);
    expect(out).toContain('<select');
    expect(out).toContain('Changing the runner ends an open pass as lost.');
  });
});
