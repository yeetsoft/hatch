import { describe, expect, it } from 'vitest';
import { agentChoices, NO_AGENT } from './agentChoices';

describe('agentChoices', () => {
  it('offers None alone where the caller holds no key', () => {
    expect(agentChoices([], null)).toEqual([{ id: NO_AGENT, label: 'None', current: true }]);
  });

  it('lists the keys in the order given, then None, last', () => {
    const choices = agentChoices([{ id: 'k1', name: 'Loop One' }], null);

    expect(choices.map((choice) => choice.label)).toEqual(['Loop One', 'None']);
  });

  it('marks the key whose name matches the agent, and not None', () => {
    const choices = agentChoices(
      [
        { id: 'k1', name: 'Loop One' },
        { id: 'k2', name: 'Loop Two' },
      ],
      'Loop Two',
    );

    expect(choices.filter((choice) => choice.current).map((choice) => choice.label)).toEqual(['Loop Two']);
  });

  it('marks None where there is no agent', () => {
    const choices = agentChoices([{ id: 'k1', name: 'Loop One' }], null);

    expect(choices.find((choice) => choice.current)).toMatchObject({ id: NO_AGENT });
  });
});
