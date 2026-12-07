import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { otherMembers } from '../lib/useHandOff';
import { AGENT, HandOffChoices, handOffOf } from './HandOffSheet';

const members = [
  { personId: 'p2', name: 'Theo', role: 'member' },
  { personId: 'p3', name: 'Ana', role: 'member' },
];

const agent = { id: 'k1', name: 'Barn Helper' };

const choices = (overrides: Partial<Parameters<typeof HandOffChoices>[0]> = {}) =>
  renderToStaticMarkup(<HandOffChoices members={members} picked={null} note="" onPick={() => {}} onNote={() => {}} onSubmit={() => {}} {...overrides} />);

describe('<HandOffChoices>', () => {
  it('lists the people as radios under a Hand off to legend, each with an avatar and a name', () => {
    const markup = choices();

    expect(markup).toContain('<legend class="peck-label">Hand off to</legend>');
    expect(markup.match(/type="radio"/g)).toHaveLength(2);
    expect(markup).toContain('Theo');
    expect(markup).toContain('Ana');
    expect(markup).toContain('peck-avatar');
  });

  it('keeps the button off until somebody is picked', () => {
    expect(choices()).toMatch(/<button[^>]*disabled=""[^>]*>Hand off<\/button>/);
    expect(choices({ picked: 'p2' })).not.toMatch(/<button[^>]*disabled=""[^>]*>Hand off<\/button>/);
  });

  it('checks the person picked, and only that one', () => {
    const markup = choices({ picked: 'p3' });

    expect(markup.match(/checked=""/g)).toHaveLength(1);
    expect([...markup.matchAll(/<input[^>]*>/g)].map((m) => m[0]).find((input) => input.includes('checked=""'))).toContain('value="p3"');
  });

  it('lists Your agent first, with its mark and the words, above the other people', () => {
    const markup = choices({ agent });

    expect(markup.match(/type="radio"/g)).toHaveLength(3);
    expect(markup.indexOf('Your agent')).toBeGreaterThan(-1);
    expect(markup.indexOf('Your agent')).toBeLessThan(markup.indexOf('Theo'));
    expect(markup).toContain(`value="${AGENT}"`);
    expect(markup.indexOf('peck-agent-mark')).toBeLessThan(markup.indexOf('Your agent'));
    expect(markup).toMatch(/<svg[^>]*aria-hidden="true"/);
  });

  it('is the one choice where the agent is all there is on the list', () => {
    const markup = choices({ members: [], agent });

    expect(markup.match(/type="radio"/g)).toHaveLength(1);
    expect(markup).toContain('Your agent');
  });

  it('checks Your agent where it is picked', () => {
    const inputs = [...choices({ agent, picked: AGENT }).matchAll(/<input[^>]*>/g)].map((m) => m[0]);

    expect(inputs.filter((input) => input.includes('checked=""'))).toHaveLength(1);
    expect(inputs.find((input) => input.includes('checked=""'))).toContain(`value="${AGENT}"`);
  });

  it('has no agent row, and no mark, where the person has no agent', () => {
    expect(choices()).not.toContain('Your agent');
    expect(choices()).not.toContain('peck-agent-mark');
    expect(choices({ agent: null })).not.toContain('Your agent');
  });

  it('has an optional note box named Note', () => {
    const markup = choices({ note: 'Seed is in the shed' });

    expect(markup).toContain('>Note</span>');
    expect(markup).toMatch(/<textarea[^>]*name="note"[^>]*placeholder="Optional"/);
    expect(markup).toContain('Seed is in the shed</textarea>');
  });
});

describe('handOffOf', () => {
  it("sends the agent's key, not a person, where the agent is picked", () => {
    expect(handOffOf(AGENT, ' For the barn ', agent)).toEqual({ to: { kind: 'key', id: 'k1' }, note: 'For the barn' });
    expect(handOffOf(AGENT, '', agent)).toEqual({ to: { kind: 'key', id: 'k1' } });
  });

  it('sends nothing for the agent once the list has none', () => {
    expect(handOffOf(AGENT, 'Hello')).toBeNull();
    expect(handOffOf(AGENT, 'Hello', null)).toBeNull();
  });

  it('sends nothing while nobody is picked, whatever the note says', () => {
    expect(handOffOf(null, 'Hello')).toBeNull();
  });

  it('sends the person and the note, trimmed', () => {
    expect(handOffOf('p2', '  Seed is in the shed \n')).toEqual({ to: { kind: 'person', id: 'p2' }, note: 'Seed is in the shed' });
  });

  it('leaves the note out where it is blank', () => {
    expect(handOffOf('p2', '')).toEqual({ to: { kind: 'person', id: 'p2' } });
    expect(handOffOf('p2', '  \n ')).toEqual({ to: { kind: 'person', id: 'p2' } });
    expect('note' in (handOffOf('p2', ' ') ?? {})).toBe(false);
  });
});

describe('otherMembers', () => {
  const full = { members: [{ personId: 'p1', name: 'Mary', role: 'owner' }, ...members] };

  it('leaves the owner out, by name', () => {
    expect(otherMembers(full, 'Mary').map((member) => member.name)).toEqual(['Theo', 'Ana']);
  });

  it('is empty for a list with nobody else in it, and while there is no list', () => {
    expect(otherMembers({ members: [full.members[0]] }, 'Mary')).toEqual([]);
    expect(otherMembers(null, 'Mary')).toEqual([]);
  });
});
