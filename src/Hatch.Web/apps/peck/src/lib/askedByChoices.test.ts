import { describe, expect, it } from 'vitest';
import { askedByChoices, NOBODY, nameToAdd } from './askedByChoices';

describe('askedByChoices', () => {
  it('lists the names in the order given, then Nobody', () => {
    expect(askedByChoices(['Cy', 'Ana'], null).map((choice) => choice.label)).toEqual(['Cy', 'Ana', 'Nobody']);
  });

  it('marks the name that asked, and not Nobody', () => {
    const choices = askedByChoices(['Cy', 'Ana'], 'Ana');

    expect(choices.filter((choice) => choice.current).map((choice) => choice.label)).toEqual(['Ana']);
  });

  it('marks Nobody where nobody asked', () => {
    expect(askedByChoices(['Cy'], null).find((choice) => choice.current)).toMatchObject({ id: NOBODY });
  });
});

describe('nameToAdd', () => {
  it('trims a name, and takes none where there is nothing in the box', () => {
    expect(nameToAdd('  Dee ')).toBe('Dee');
    expect(nameToAdd('   ')).toBeNull();
  });
});
