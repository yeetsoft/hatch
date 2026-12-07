import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { ListPeople, peopleShown } from './ListPeople';

const people = (...names: string[]) => names.map((name, at) => ({ personId: `p${at}`, name, role: at === 0 ? 'owner' : 'member' }));

describe('peopleShown', () => {
  it('puts the person first, wherever they are among the members', () => {
    expect(peopleShown(people('Ann', 'Mary', 'Bo'), 'Mary')).toEqual({ own: 'Mary', others: ['Ann', 'Bo'], more: 0 });
  });

  it('shows three in all and counts the rest', () => {
    expect(peopleShown(people('A', 'B', 'C', 'D', 'E'), 'C')).toEqual({ own: 'C', others: ['A', 'B'], more: 2 });
  });

  it('shows exactly three without a count', () => {
    expect(peopleShown(people('A', 'B', 'C'), 'A').more).toBe(0);
  });

  it('shows three of the others where the person is not yet known', () => {
    expect(peopleShown(people('A', 'B', 'C', 'D'), undefined)).toEqual({ own: undefined, others: ['A', 'B', 'C'], more: 1 });
  });
});

describe('<ListPeople>', () => {
  const draw = (names: string[], ownerName: string | undefined, isOwner = false) =>
    renderToStaticMarkup(<ListPeople listKey="HOME" members={people(...names)} ownerName={ownerName} isOwner={isOwner} open={[]} />);

  it('draws the person’s own avatar as the sign-out button, then the others, in a group naming everyone', () => {
    const markup = draw(['Ann', 'Mary', 'Bo', 'Cy', 'Di'], 'Mary');

    expect(markup).toContain('role="group"');
    expect(markup).toContain('aria-label="People in this list: Mary, Ann, Bo, Cy, Di"');
    expect(markup.indexOf('Signed in as Mary')).toBeLessThan(markup.indexOf('peck-list-person'));
    expect(markup.match(/peck-list-person"/g)).toHaveLength(2);
    expect(markup).toContain('+2');
  });

  it('draws the others as one button that opens the sheet of the list’s people, apart from the sign-out one', () => {
    const markup = draw(['Ann', 'Mary', 'Bo'], 'Mary');

    expect(markup).toMatch(/<button[^>]*class="peck-list-others"[^>]*aria-label="People in this list"[^>]*aria-haspopup="dialog"/);
    expect(markup.indexOf('Signed in as Mary')).toBeLessThan(markup.indexOf('peck-list-others'));
    expect(markup.match(/<button/g)).toHaveLength(2);
  });

  it('says to the owner that more can be added', () => {
    expect(draw(['Mary', 'Bo'], 'Mary', true)).toContain('aria-label="People in this list, and adding more"');
  });

  it('draws a dashed plus for an owner who is alone, as the way to add people', () => {
    const markup = draw(['Mary'], 'Mary', true);

    expect(markup).toContain('peck-list-others--add');
    expect(markup).toContain('aria-label="Add people to this list"');
    expect(markup).toContain('peck-list-add');
    expect(markup).toContain('Signed in as Mary');
  });

  it('draws no plus for somebody alone who may add nobody', () => {
    expect(draw(['Mary'], 'Mary')).not.toContain('peck-list-others');
  });

  it('draws no count for three or fewer', () => {
    expect(draw(['Ann', 'Mary', 'Bo'], 'Mary')).not.toContain('peck-list-people-more');
  });

  it('draws nothing for a list with no one in it and no known person', () => {
    expect(draw([], undefined)).toBe('');
  });
});
