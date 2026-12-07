import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { AskAgentChoices } from './AskAgentSheet';

const choices = (overrides: Partial<Parameters<typeof AskAgentChoices>[0]> = {}) =>
  renderToStaticMarkup(<AskAgentChoices note="" onNote={() => {}} onSubmit={() => {}} {...overrides} />);

describe('<AskAgentChoices>', () => {
  it('shows the agent’s mark and the words Your agent', () => {
    const markup = choices();

    expect(markup).toContain('peck-agent-mark');
    expect(markup).toContain('Your agent');
  });

  it('has an optional box asking What do you want?', () => {
    const markup = choices({ note: 'Draft the invite' });

    expect(markup).toContain('>What do you want?</span>');
    expect(markup).toMatch(/<textarea[^>]*placeholder="Optional"/);
    expect(markup).toContain('Draft the invite</textarea>');
  });

  it('keeps Draft it always on, with nothing typed', () => {
    expect(choices()).not.toMatch(/<button[^>]*class="peck-sheet-choice peck-ask-agent-button"[^>]*disabled/);
    expect(choices()).toContain('>Draft it</button>');
  });

  it('says No signal where there is none, and nothing where there is', () => {
    expect(choices({ noSignal: true })).toContain('No signal. Your agent is told when this phone has signal.');
    expect(choices()).not.toContain('No signal');
    expect(choices({ noSignal: false })).not.toContain('No signal');
  });
});
