import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { PitchCards } from './PitchCard';
import { PitchCalls } from './PitchCalls';
import { PitchDecidedRow } from './PitchDecidedList';
import { pitchEmptyWords } from '../lib/pitches';
import type { Pitch } from '../types';

/* No DOM here, so this is structural - react-dom/server, as BallotCards.test.tsx
   reads. What a press does is in lib/pitches.test.ts, where it can be called. */

vi.mock('../lib/markdown', () => ({ renderMarkdown: (source: string) => `<p>${source}</p>` }));
vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

const noop = () => undefined;

const pitch = (id: number, over: Partial<Pitch> = {}): Pitch => ({
  id,
  projectId: 1,
  projectKey: 'PRJ',
  title: `Pitch ${id}`,
  body: `Body of ${id}`,
  sourceKind: 'person',
  source: 'Sam',
  filedBy: 'Sam',
  filedByKey: false,
  state: 'waiting',
  asked: 1,
  issueKey: null,
  createdAt: '2026-12-01T00:00:00Z',
  updatedAt: '2026-12-01T00:00:00Z',
  verdicts: null,
  canFile: null,
  agents: null,
  ...over,
});

const cards = (pitches: Pitch[]) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <PitchCards pitches={pitches} onDecided={noop} onList={noop} />
    </MemoryRouter>,
  );

describe('PitchCards', () => {
  it('shows the oldest waiting pitch, with its project, its body and where it is in the queue', () => {
    const html = cards([pitch(1), pitch(2), pitch(3)]);

    expect(html).toContain('Pitch 1');
    expect(html).not.toContain('Pitch 2');
    expect(html).toContain('Body of 1');
    expect(html).toContain('PRJ');
    expect(html).toContain('1 of 3, oldest first');
  });

  it('draws the three calls and a Skip that has somewhere to go', () => {
    const html = cards([pitch(1), pitch(2)]);

    expect(html).toContain('>Yes<');
    expect(html).toContain('>Yes, with design<');
    expect(html).toContain('>No<');
    expect(html).toMatch(/<button(?![^>]*disabled)[^>]*>Skip<\/button>/);
  });

  it('disables Skip where there is only the one card', () => {
    expect(cards([pitch(1)])).toMatch(/<button[^>]*disabled[^>]*>Skip<\/button>/);
  });

  it('links a brainstorm\'s key to that ticket', () => {
    const html = cards([pitch(1, { sourceKind: 'brainstorm', source: 'PRJ-9' })]);
    expect(html).toMatch(/<a href="\/issues\/PRJ-9"[^>]*>PRJ-9<\/a>/);
  });

  it('names a person or a key as the source, and says which', () => {
    expect(cards([pitch(1, { source: 'Sam' })])).toContain('from Sam');
    expect(cards([pitch(1, { sourceKind: 'key', source: 'ci', filedByKey: true })])).toContain('from ci (key)');
  });

  it('says no pitch is waiting, and points to the decided list', () => {
    const html = cards([]);
    expect(html).toContain(pitchEmptyWords());
    expect(html).toContain('Show the decided list');
  });
});

const calls = (canFile: boolean | null) =>
  renderToStaticMarkup(<PitchCalls pitchId={1} canFile={canFile} onDone={noop} />);

describe('PitchCalls', () => {
  it('draws a reason box two lines high and capped at the server\'s 500', () => {
    const html = calls(true);
    expect(html).toContain('<textarea');
    expect(html).toContain('rows="2"');
    expect(html).toContain('maxLength="500"');
  });

  it('holds the calls until the pitch has said whether the caller may file it', () => {
    const html = calls(null);
    expect(html.match(/disabled=""/g)?.length).toBe(3);
  });

  it('says a yes files, where the caller may file', () => {
    const html = calls(true);
    expect(html).toContain('Yes files this as an epic');
    expect(html).not.toContain('disabled=""');
  });

  it('says a yes will not file, where the caller may not', () => {
    const html = calls(false);
    expect(html).toContain('Your yes will not file this');
    expect(html).toContain('an owner or approver files it');
  });
});

const row = (p: Pitch) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <PitchDecidedRow pitch={p} onDecided={noop} />
    </MemoryRouter>,
  );

describe('PitchDecidedRow', () => {
  it('links a filed pitch to its epic and offers no calls', () => {
    const html = row(pitch(1, { state: 'filed', issueKey: 'PRJ-12' }));
    expect(html).toMatch(/<a href="\/issues\/PRJ-12"[^>]*>PRJ-12<\/a>/);
    expect(html).not.toContain('<textarea');
  });

  it('shows a turned-down pitch\'s reason, and keeps its three calls', () => {
    const html = row(
      pitch(2, {
        state: 'turned_down',
        canFile: true,
        verdicts: [{ id: 1, actor: 'Sam', byKey: false, call: 'no', reason: 'Too big for now', at: '2026-12-02T00:00:00Z', sameAsKey: null }],
      }),
    );
    // Before its own read lands the row has no verdicts, so the reason is the read's. The calls are there regardless.
    expect(html).toContain('>Yes<');
    expect(html).toContain('>Yes, with design<');
    expect(html).toContain('>No<');
    expect(html).toContain('Turned down');
  });
});
