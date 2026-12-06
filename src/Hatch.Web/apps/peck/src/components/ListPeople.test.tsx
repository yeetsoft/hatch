import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { ListPeople, peopleShown } from './ListPeople';

const people = (...names: string[]) => names.map((name) => ({ name }));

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
  it('draws the person’s own avatar as the sign-out button, then the others, in a group naming everyone', () => {
    const markup = renderToStaticMarkup(<ListPeople members={people('Ann', 'Mary', 'Bo', 'Cy', 'Di')} ownerName="Mary" />);

    expect(markup).toContain('role="group"');
    expect(markup).toContain('aria-label="People in this list: Mary, Ann, Bo, Cy, Di"');
    expect(markup.indexOf('Signed in as Mary')).toBeLessThan(markup.indexOf('peck-list-person'));
    expect(markup.match(/peck-list-person"/g)).toHaveLength(2);
    expect(markup).toContain('+2');
  });

  it('draws no count for three or fewer', () => {
    expect(renderToStaticMarkup(<ListPeople members={people('Ann', 'Mary', 'Bo')} ownerName="Mary" />)).not.toContain('peck-list-people-more');
  });

  it('draws nothing for a list with no one in it and no known person', () => {
    expect(renderToStaticMarkup(<ListPeople members={[]} ownerName={undefined} />)).toBe('');
  });
});
