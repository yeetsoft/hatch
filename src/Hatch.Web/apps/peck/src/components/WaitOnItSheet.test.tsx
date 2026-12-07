import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { NO_SEARCH_WORDS, type Found } from '../lib/ticketSearch';
import { WaitOnItBody } from './WaitOnItSheet';

const gate = { key: 'HA-1', title: 'Mend the gate', column: 'To Do' };

const draw = (over: { typed?: string; found?: Found; signal?: boolean; waitsOn?: string[] } = {}) =>
  renderToStaticMarkup(<WaitOnItBody typed={over.typed ?? ''} found={over.found ?? { kind: 'idle' }} signal={over.signal ?? true} waitsOn={over.waitsOn ?? []} />);

describe('<WaitOnItBody>', () => {
  it('is one labelled box and a status line, with no rows before anything is typed', () => {
    const markup = draw();

    expect(markup).toContain('Ticket key or words');
    expect(markup.match(/<input/g)).toHaveLength(1);
    expect(markup).toContain('role="status"');
    expect(markup).not.toContain('peck-wait-choice');
  });

  it('draws each ticket found as a button naming its key, title and column', () => {
    const markup = draw({ typed: 'gate', found: { kind: 'ok', tickets: [gate] } });

    expect(markup).toContain('aria-label="Wait on HA-1, Mend the gate, To Do"');
    expect(markup).toContain('Mend the gate');
    expect(markup).toContain('>To Do<');
  });

  it('says no ticket matches', () => {
    expect(draw({ typed: 'zzz', found: { kind: 'ok', tickets: [] } })).toContain('No ticket matches');
  });

  it('with no signal says it cannot search and offers a whole key as Wait on HA-12', () => {
    const markup = draw({ typed: 'ha-12', signal: false });

    expect(markup).toContain(NO_SEARCH_WORDS);
    expect(markup).toMatch(/<button[^>]*aria-label="Wait on HA-12, checked when signal returns"[^>]*>/);
    expect(markup).toContain('Wait on <span class="peck-count">HA-12</span>');
    expect(markup).toContain('Checked when signal returns');
  });

  it('with no signal offers nothing for words that are not a key', () => {
    const markup = draw({ typed: 'mend the gate', signal: false });

    expect(markup).toContain(NO_SEARCH_WORDS);
    expect(markup).not.toContain('peck-wait-choice');
  });
});
