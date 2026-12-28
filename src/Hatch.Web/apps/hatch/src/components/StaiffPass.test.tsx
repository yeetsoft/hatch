import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it } from 'vitest';
import { StaiffPass, StaiffPassDetail } from './StaiffPass';
import type { PartPassDetail, PartPassRow } from '../types';

const NOW = new Date('2026-12-24T12:00:00Z');
const ago = (minutes: number): string => new Date(NOW.getTime() - minutes * 60_000).toISOString();

/* Every field a pass wrote carries markup that would do something if it were
   read as markup. Drawn as text, the angle bracket is escaped, so no tag the
   page did not write is in the output. */
const BAD = '<img src=x onerror=alert(1)>';

const row = (over: Partial<PartPassRow> = {}): PartPassRow => ({
  id: 1,
  createdAt: ago(30),
  wokeBy: [{ kind: 'change', sentence: `woke ${BAD}` }],
  stage: 'look',
  takenAt: ago(29),
  endedAt: ago(28),
  outcome: 'refused',
  why: `why ${BAD}`,
  glanceModel: 'haiku',
  glanceTokens: 10,
  glanceCost: 0.001,
  lookModel: 'sonnet',
  lookTokens: 20,
  lookCost: 0.01,
  ...over,
});

const note = (id: number, over: Record<string, unknown> = {}) => ({
  id, subject: `S${id}`, watching: `watching ${BAD}`, expects: `expects ${BAD}`, lookAt: ago(-10), corrected: false, ...over,
});

const detail = (over: Partial<PartPassDetail> = {}): PartPassDetail => ({
  pass: row(),
  head: BAD,
  glanceText: `given ${BAD}`,
  glanceAnswer: `glance answer ${BAD}`,
  lookText: `look text ${BAD}`,
  lookAnswer: `look answer ${BAD}`,
  notebookBefore: JSON.stringify([note(1), note(2, { watching: 'old' }), note(3)]),
  notebookAfter: JSON.stringify([note(1), note(2, { watching: `new ${BAD}` }), note(4)]),
  say: JSON.stringify([{ text: `say ${BAD}`, ticket: 'HA-1' }]),
  proposals: JSON.stringify([{ kind: `kind ${BAD}`, ticket: 'HA-2', reason: `reason ${BAD}` }]),
  read: JSON.stringify(['HA-3']),
  seen: [],
  seenEventId: 1,
  ...over,
});

const draw = (node: React.ReactElement): string => renderToStaticMarkup(<MemoryRouter>{node}</MemoryRouter>);

describe('a pass drawn as text', () => {
  it('escapes markup in every text it holds, so none of it is an element', () => {
    const out = draw(<StaiffPassDetail detail={detail()} />);

    expect(out).not.toContain('<img');
    expect(out).not.toContain('onerror=alert(1)>');
    for (const word of ['given', 'look text', 'say', 'reason', 'glance answer', 'look answer', 'watching', 'new']) {
      expect(out).toContain(`${word} &lt;img src=x onerror=alert(1)&gt;`);
    }
  });

  it('draws a said or proposed text that is not JSON raw, still as text', () => {
    const out = draw(<StaiffPassDetail detail={detail({ say: BAD, proposals: BAD })} />);
    expect(out).not.toContain('<img');
    expect(out).toContain('&lt;img src=x onerror=alert(1)&gt;');
  });

  it('draws the row’s own words as text', () => {
    const out = draw(<StaiffPass pass={row()} now={NOW} />);
    expect(out).not.toContain('<img');
    expect(out).toContain('woke &lt;img src=x onerror=alert(1)&gt;');
    expect(out).toContain('Refused: why &lt;img');
  });

  it('marks the notebook’s new, changed and gone threads', () => {
    const out = draw(<StaiffPassDetail detail={detail()} />);
    expect(out).toContain('>new</span>');
    expect(out).toContain('>changed</span>');
    expect(out).toContain('>gone</span>');
  });

  it('says the notebook was not kept where its JSON is empty or malformed', () => {
    expect(draw(<StaiffPassDetail detail={detail({ notebookBefore: '' })} />)).toContain('The notebook was not kept.');
    expect(draw(<StaiffPassDetail detail={detail({ notebookAfter: '{' })} />)).toContain('The notebook was not kept.');
    expect(draw(<StaiffPassDetail detail={detail({ notebookAfter: null })} />)).toContain('The notebook was not kept.');
  });

  it('links a ticket it named to the ticket', () => {
    const out = draw(<StaiffPassDetail detail={detail()} />);
    expect(out).toContain('href="/issues/HA-1"');
    expect(out).toContain('href="/issues/HA-2"');
    expect(out).toContain('href="/issues/HA-3"');
  });

  it('draws what a pass dropped under Did, apart from what it proposed, one line each, as text', () => {
    const why = `dropped: set-human-work on HA-5: already proposed; set-human-work on HA-6: ${BAD}`;
    const out = draw(<StaiffPassDetail detail={detail({ pass: row({ why }) })} />);

    expect(out).toContain('>Dropped</h5>');
    expect(out).toContain('set-human-work on HA-5: already proposed');
    expect(out).toContain('set-human-work on HA-6: &lt;img src=x onerror=alert(1)&gt;');
    expect(out).not.toContain('dropped: ');
    expect(out).not.toContain('<img');
    expect(out.indexOf('>Dropped</h5>')).toBeGreaterThan(out.indexOf('>Did</h4>'));
    expect(out.indexOf('>Dropped</h5>')).toBeLessThan(out.indexOf('>Cost</h4>'));
  });

  it('draws nothing new where the why is a refused or failed pass’s reason', () => {
    expect(draw(<StaiffPassDetail detail={detail({ pass: row({ why: 'it broke a rule' }) })} />)).not.toContain('Dropped');
    expect(draw(<StaiffPassDetail detail={detail({ pass: row({ why: null }) })} />)).not.toContain('Dropped');
  });
});
