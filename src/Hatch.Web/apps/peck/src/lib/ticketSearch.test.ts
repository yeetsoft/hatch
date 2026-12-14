import { describe, expect, it } from 'vitest';
import { asKey, choiceLabel, choices, NO_MATCH_WORDS, NO_SEARCH_NAME_WORDS, NO_SEARCH_WORDS, SEARCH_FAILED_WORDS, SEARCHING_WORDS, waitChange, waitingOn, type Found } from './ticketSearch';

const gate = { key: 'HA-1', title: 'Mend the gate', column: 'To Do' };
const shed = { key: 'HA-2', title: 'Paint the shed', column: 'In Progress' };
const ok = (...tickets: (typeof gate)[]): Found => ({ kind: 'ok', tickets });

describe('asKey', () => {
  it('takes a whole key in any case, upper-cased, and trims it', () => {
    expect(asKey('ha-12')).toBe('HA-12');
    expect(asKey('  HA-12 ')).toBe('HA-12');
    expect(asKey('PECK2-7')).toBe('PECK2-7');
  });

  it('takes nothing else', () => {
    for (const text of ['', 'HA', 'HA-', '12', '-12', 'HA-12 gate', 'mend the gate', '2A-1', 'HA-1a']) expect(asKey(text)).toBeNull();
  });
});

describe('choices', () => {
  const base = { typed: 'gate', signal: true, waitsOn: [] as string[] };

  it('says nothing and offers nothing before anything is typed', () => {
    expect(choices({ ...base, typed: '', found: { kind: 'idle' } })).toEqual({ rows: [], line: '' });
    expect(choices({ ...base, typed: '  ', found: ok(gate) })).toEqual({ rows: [], line: '' });
  });

  it('says it is searching, then lists what was found', () => {
    expect(choices({ ...base, found: { kind: 'searching' } })).toEqual({ rows: [], line: SEARCHING_WORDS });
    expect(choices({ ...base, found: ok(gate, shed) })).toEqual({ rows: [gate, shed], line: '' });
  });

  it('leaves out a ticket the todo already waits on, whatever the case', () => {
    expect(choices({ ...base, waitsOn: ['ha-1'], found: ok(gate, shed) }).rows).toEqual([shed]);
  });

  it('says no ticket matches where none is left to offer', () => {
    expect(choices({ ...base, found: ok() })).toEqual({ rows: [], line: NO_MATCH_WORDS });
    expect(choices({ ...base, waitsOn: ['HA-1'], found: ok(gate) })).toEqual({ rows: [], line: NO_MATCH_WORDS });
  });

  it('says when it could not search', () => {
    expect(choices({ ...base, found: { kind: 'failed' } })).toEqual({ rows: [], line: SEARCH_FAILED_WORDS });
  });

  it('with no signal offers only a whole key typed in, unchecked, and says why it cannot search', () => {
    expect(choices({ typed: 'ha-12', signal: false, waitsOn: [], found: { kind: 'idle' } })).toEqual({
      rows: [{ key: 'HA-12', title: '', column: '', unchecked: true }],
      line: NO_SEARCH_WORDS,
    });
    expect(choices({ typed: 'mend the gate', signal: false, waitsOn: [], found: ok(gate) })).toEqual({ rows: [], line: NO_SEARCH_WORDS });
    expect(NO_SEARCH_WORDS).toBe('No signal, so Peck cannot search. Type a whole ticket key to wait on it.');
  });

  it('reads a search that could not reach Hatch as no signal', () => {
    expect(choices({ ...base, typed: 'HA-3', found: { kind: 'no-signal' } }).rows).toEqual([{ key: 'HA-3', title: '', column: '', unchecked: true }]);
  });

  it('does not offer a key typed in with no signal when the todo already waits on it', () => {
    expect(choices({ typed: 'HA-12', signal: false, waitsOn: ['HA-12'], found: { kind: 'idle' } }).rows).toEqual([]);
  });
});

describe('choiceLabel', () => {
  it('names the key, title and column, or says an unchecked key is checked when signal returns', () => {
    expect(choiceLabel(gate)).toBe('Wait on HA-1, Mend the gate, To Do');
    expect(choiceLabel({ key: 'HA-12', title: '', column: '', unchecked: true })).toBe('Wait on HA-12, checked when signal returns');
  });
});

describe('waitChange', () => {
  it('carries what the screen showed, and nothing for a key no one has seen', () => {
    expect(waitChange('AAA-1', gate)).toEqual({ kind: 'wait', todo: 'AAA-1', ticket: 'HA-1', shown: { title: 'Mend the gate', column: 'To Do' } });
    expect(waitChange('AAA-1', { key: 'HA-12', title: '', column: '', unchecked: true })).toEqual({ kind: 'wait', todo: 'AAA-1', ticket: 'HA-12' });
  });
});

describe('waitingOn', () => {
  it('lists the keys the todo waits on, not the ones it is only tied to', () => {
    const ticket = { title: '', column: '', landed: false };
    expect(waitingOn([{ ...ticket, key: 'HA-1', waits: true }, { ...ticket, key: 'HA-2', waits: false }, { ...ticket, key: '', waits: true }])).toEqual(['HA-1']);
    expect(waitingOn(undefined)).toEqual([]);
  });
});

describe('naming a ticket in a note', () => {
  const base = { typed: 'gate', signal: true, waitsOn: ['HA-1'], use: 'name' as const };

  it('offers every ticket found, one a todo already waits on too', () => {
    expect(choices({ ...base, found: ok(gate, shed) })).toEqual({ rows: [gate, shed], line: '' });
    expect(choices({ ...base, found: ok() })).toEqual({ rows: [], line: NO_MATCH_WORDS });
  });

  it('says it cannot search with no signal, and offers nothing, even for a whole key', () => {
    expect(choices({ ...base, typed: 'HA-12', signal: false, found: { kind: 'idle' } })).toEqual({ rows: [], line: NO_SEARCH_NAME_WORDS });
    expect(NO_SEARCH_NAME_WORDS).toBe('No signal, so Peck cannot search. Type the key into the note yourself.');
  });

  it('says the same where the search could not reach Hatch', () => {
    expect(choices({ ...base, typed: 'HA-12', found: { kind: 'no-signal' } })).toEqual({ rows: [], line: NO_SEARCH_NAME_WORDS });
  });

  it('says it is searching and where the search failed, as it does to wait', () => {
    expect(choices({ ...base, found: { kind: 'searching' } }).line).toBe(SEARCHING_WORDS);
    expect(choices({ ...base, found: { kind: 'failed' } }).line).toBe(SEARCH_FAILED_WORDS);
  });

  it('labels a row as an Add of the key, title and column', () => {
    expect(choiceLabel(gate, 'name')).toBe('Add HA-1, Mend the gate, To Do');
    expect(choiceLabel({ key: 'HA-12', title: '', column: '' }, 'name')).toBe('Add HA-12');
  });

  it('leaves waiting as it was: no use is waiting', () => {
    expect(choices({ typed: 'gate', signal: true, waitsOn: ['HA-1'], found: ok(gate, shed) })).toEqual({ rows: [shed], line: '' });
    expect(choices({ typed: 'ha-12', signal: false, waitsOn: [], found: { kind: 'idle' } }).rows).toEqual([{ key: 'HA-12', title: '', column: '', unchecked: true }]);
    expect(choiceLabel(gate)).toBe('Wait on HA-1, Mend the gate, To Do');
  });
});
