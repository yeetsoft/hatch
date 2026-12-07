import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { agentNameOf, openCountFor, PeopleBody, PEOPLE_NEED_SIGNAL, peopleSentence, type PeopleBodyProps } from './PeopleSheet';

const members = [
  { personId: 'p1', name: 'Mary Hale', role: 'owner' },
  { personId: 'p2', name: 'Theo Park', role: 'member' },
];

const draw = (over: Partial<PeopleBodyProps> = {}) =>
  renderToStaticMarkup(
    <PeopleBody
      listKey="HOME"
      members={members}
      ownName="Mary Hale"
      isOwner
      signal
      busy={false}
      typed=""
      found={[]}
      readFailed={false}
      sentence={null}
      open={[]}
      {...over}
    />,
  );

describe('<PeopleBody> for the owner', () => {
  it('lists the people, says who owns the list and marks the owner', () => {
    const markup = draw();

    expect(markup).toContain('Mary Hale owns this list.');
    expect(markup).toContain('Theo Park');
    expect(markup.match(/>Owner</g)).toHaveLength(1);
  });

  it('offers Remove on the others, never on the person themselves', () => {
    const markup = draw();

    expect(markup).toContain('aria-label="Remove Theo Park"');
    expect(markup).not.toContain('aria-label="Remove Mary Hale"');
  });

  it('offers a search, and a person found to add', () => {
    const markup = draw({ typed: 'ann', found: [{ id: 'p3', name: 'Ann Lee' }] });

    expect(markup).toContain('type="search"');
    expect(markup).toContain('value="ann"');
    expect(markup).toContain('aria-label="Add Ann Lee"');
  });

  it('says so where nobody matches, and where Hatch’s people could not be read', () => {
    expect(draw({ typed: 'zzz' })).toContain('Nobody else matches.');
    expect(draw({ typed: 'zzz', readFailed: true })).toContain('Peck could not read who can be added.');
    expect(draw({ typed: '' })).not.toContain('Nobody else matches.');
  });

  it('shows the sentence Hatch gave, as an alert', () => {
    const markup = draw({ sentence: 'HOME would be left with no owner' });

    expect(markup).toMatch(/<p role="alert"[^>]*>HOME would be left with no owner<\/p>/);
  });

  it('with no signal, says so and disables the search, Add and Remove', () => {
    const markup = draw({ signal: false, typed: 'ann', found: [{ id: 'p3', name: 'Ann Lee' }] });

    expect(markup).toContain(PEOPLE_NEED_SIGNAL);
    expect(markup).toMatch(/<input[^>]*type="search"[^>]*disabled=""/);
    expect(markup).toMatch(/<button[^>]*disabled=""[^>]*aria-label="Remove Theo Park"/);
    expect(markup).toMatch(/<button[^>]*disabled=""[^>]*aria-label="Add Ann Lee"/);
  });
});

describe('<PeopleBody> for somebody who is not the owner', () => {
  const markup = draw({ ownName: 'Theo Park', isOwner: false });

  it('shows the people and who owns the list', () => {
    expect(markup).toContain('Mary Hale owns this list.');
    expect(markup).toContain('Theo Park');
  });

  it('has nothing to press but its own agent row, and no search', () => {
    expect(markup).not.toContain('aria-label="Remove');
    expect(markup).not.toContain('aria-label="Add');
    expect(markup).not.toContain('<input');
    expect(markup).not.toContain(PEOPLE_NEED_SIGNAL);
    expect(markup).toContain('aria-label="Your agent: None. Change"');
  });
});

describe('<PeopleBody> and its own agent row', () => {
  it('reads None where the reader has no agent, and the key’s name where they do', () => {
    expect(draw()).toContain('aria-label="Your agent: None. Change"');
    expect(draw({ members: [{ ...members[0], agent: 'Loop One' }, members[1]] })).toContain('aria-label="Your agent: Loop One. Change"');
  });

  it('says nothing of another member’s agent', () => {
    const markup = draw({ members: [members[0], { ...members[1], agent: 'Loop Two' }] });

    expect(markup).not.toContain('Loop Two');
  });
});

describe('agentNameOf', () => {
  it('gives the reader’s own agent’s name, by their own row', () => {
    expect(agentNameOf([{ ...members[0], agent: 'Loop One' }, members[1]], 'Mary Hale')).toBe('Loop One');
  });

  it('gives null where the reader has none, or is not found', () => {
    expect(agentNameOf(members, 'Mary Hale')).toBeNull();
    expect(agentNameOf(members, undefined)).toBeNull();
  });
});

describe('openCountFor', () => {
  const open = (assignee: { kind: string; id: string; name: string } | null) => ({ assignee });

  it('counts the open todos a key assignee of that name holds, and no other', () => {
    const rows = [open({ kind: 'key', id: 'k1', name: 'Loop One' }), open({ kind: 'key', id: 'k1', name: 'Loop One' }), open({ kind: 'person', id: 'p1', name: 'Loop One' }), open(null)];

    expect(openCountFor(rows, 'Loop One')).toBe(2);
  });

  it('is 0 for no agent', () => {
    expect(openCountFor([open({ kind: 'key', id: 'k1', name: 'Loop One' })], null)).toBe(0);
  });
});

describe('peopleSentence', () => {
  it('gives Hatch’s own sentence for a refusal', () => {
    expect(peopleSentence({ kind: 'refused', status: 409, sentence: 'HOME would be left with no owner' })).toBe('HOME would be left with no owner');
  });

  it('says what each of the other ends is', () => {
    expect(peopleSentence({ kind: 'no-signal' })).toBe(PEOPLE_NEED_SIGNAL);
    expect(peopleSentence({ kind: 'signed-out' })).toContain('Sign in');
    expect(peopleSentence({ kind: 'failed' })).toContain('could not');
  });
});
