import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { NO_SEARCH_NAME_WORDS, type Found } from '../lib/ticketSearch';
import { WaitOnItBody } from './WaitOnItSheet';

const gate = { key: 'HA-1', title: 'Mend the gate', column: 'To Do' };
const done = { key: 'HA-2', title: 'Paint the shed', column: 'Done' };

const draw = (over: { typed?: string; found?: Found; signal?: boolean; waitsOn?: string[] } = {}) =>
  renderToStaticMarkup(<WaitOnItBody use="name" typed={over.typed ?? ''} found={over.found ?? { kind: 'idle' }} signal={over.signal ?? true} waitsOn={over.waitsOn ?? []} />);

describe('<WaitOnItBody> to name a ticket', () => {
  it('draws each ticket found, landed or not, as an Add of its key, title and column', () => {
    const markup = draw({ typed: 'a', found: { kind: 'ok', tickets: [gate, done] } });

    expect(markup).toContain('aria-label="Add HA-1, Mend the gate, To Do"');
    expect(markup).toContain('aria-label="Add HA-2, Paint the shed, Done"');
  });

  it('with no signal says it cannot search and offers nothing, not even a whole key', () => {
    const markup = draw({ typed: 'ha-12', signal: false });

    expect(markup).toContain(NO_SEARCH_NAME_WORDS);
    expect(markup).not.toContain('peck-wait-choice');
    expect(markup).not.toContain('Checked when signal returns');
  });

  it('offers a ticket a todo already waits on', () => {
    expect(draw({ typed: 'a', found: { kind: 'ok', tickets: [gate] }, waitsOn: ['HA-1'] })).toContain('aria-label="Add HA-1, Mend the gate, To Do"');
  });
});
