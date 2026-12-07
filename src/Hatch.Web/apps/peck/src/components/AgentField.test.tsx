import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { NO_AGENT } from '../lib/agentChoices';
import { AgentBody, agentSentence, AGENT_NEEDS_SIGNAL, AgentRow, comingBack, decideChoice, type AgentBodyProps } from './AgentField';

const keys = [
  { id: 'k1', name: 'Loop One' },
  { id: 'k2', name: 'Loop Two' },
];

const draw = (over: Partial<AgentBodyProps> = {}) =>
  renderToStaticMarkup(
    <AgentBody agentName={null} keys={keys} asked={true} signal busy={false} phase="pick" pending={null} openCount={0} sentence={null} {...over} />,
  );

describe('decideChoice', () => {
  it('does nothing for the choice already in', () => {
    expect(decideChoice(null, { id: NO_AGENT, label: 'None', current: true })).toEqual({ kind: 'ignore' });
    expect(decideChoice('Loop One', { id: 'k1', label: 'Loop One', current: true })).toEqual({ kind: 'ignore' });
  });

  it('applies at once where there was no prior agent', () => {
    const choice = { id: 'k1', label: 'Loop One', current: false };

    expect(decideChoice(null, choice)).toEqual({ kind: 'apply', choice });
  });

  it('asks to confirm a swap over a prior agent', () => {
    const choice = { id: 'k2', label: 'Loop Two', current: false };

    expect(decideChoice('Loop One', choice)).toEqual({ kind: 'confirm', choice });
  });

  it('asks to confirm taking the agent out, the same as a swap', () => {
    const choice = { id: NO_AGENT, label: 'None', current: false };

    expect(decideChoice('Loop One', choice)).toEqual({ kind: 'confirm', choice });
  });
});

describe('comingBack', () => {
  it('says None for no open todos, and counts them otherwise', () => {
    expect(comingBack(0)).toBe('None will come back to you.');
    expect(comingBack(1)).toBe('1 will come back to you.');
    expect(comingBack(3)).toBe('3 will come back to you.');
  });
});

describe('agentSentence', () => {
  it('gives Hatch’s own sentence for a refusal', () => {
    expect(agentSentence({ kind: 'refused', status: 400, sentence: 'there is no such key' })).toBe('there is no such key');
  });

  it('says what each of the other ends is', () => {
    expect(agentSentence({ kind: 'no-signal' })).toBe(AGENT_NEEDS_SIGNAL);
    expect(agentSentence({ kind: 'signed-out' })).toContain('Sign in');
    expect(agentSentence({ kind: 'failed' })).toContain('could not');
  });
});

describe('<AgentRow>', () => {
  it('names the key already in, or None', () => {
    expect(renderToStaticMarkup(<AgentRow agentName="Loop One" signal />)).toContain('aria-label="Your agent: Loop One. Change"');
    expect(renderToStaticMarkup(<AgentRow agentName={null} signal />)).toContain('aria-label="Your agent: None. Change"');
  });

  it('with no signal, disables the button and says so', () => {
    const markup = renderToStaticMarkup(<AgentRow agentName={null} signal={false} />);

    expect(markup).toMatch(/<button[^>]*disabled=""/);
    expect(markup).toContain(AGENT_NEEDS_SIGNAL);
  });
});

describe('<AgentBody> picking', () => {
  it('lists the caller’s own keys, then None, marking the one already in', () => {
    const markup = draw({ agentName: 'Loop Two' });

    expect(markup).toContain('Loop One');
    expect(markup).toContain('Loop Two');
    expect(markup).toMatch(/aria-current="true"[^>]*>\s*<span class="peck-choice-label">Loop Two<\/span>/);
  });

  it('says so, with a link to the docs, where the caller has no keys', () => {
    const markup = draw({ keys: [] });

    expect(markup).toContain('You have no keys.');
    expect(markup).toContain('href="/docs/peck#setting-up-your-agent"');
    expect(markup).not.toContain('peck-choices');
  });

  it('with no signal, says so under the choices', () => {
    expect(draw({ signal: false })).toContain(AGENT_NEEDS_SIGNAL);
  });

  it('shows the sentence Hatch gave, as an alert, and still offers the choices', () => {
    const markup = draw({ sentence: 'there is no such key' });

    expect(markup).toMatch(/<p role="alert"[^>]*>there is no such key<\/p>/);
    expect(markup).toContain('Loop One');
  });
});

describe('<AgentBody> confirming', () => {
  const pending = { id: 'k2', label: 'Loop Two', current: false };

  it('says how many open todos come back, and offers Confirm and Back', () => {
    const markup = draw({ phase: 'confirm', pending, openCount: 2 });

    expect(markup).toContain('2 will come back to you.');
    expect(markup).toContain('>Confirm<');
    expect(markup).toContain('>Back<');
  });

  it('says None for taking the agent all the way out with nothing open', () => {
    const none = { id: NO_AGENT, label: 'None', current: false };
    const markup = draw({ phase: 'confirm', pending: none, openCount: 0 });

    expect(markup).toContain('None will come back to you.');
  });

  it('disables Confirm, not Back, with no signal', () => {
    const markup = draw({ phase: 'confirm', pending, signal: false });

    expect(markup).toMatch(/<button[^>]*disabled=""[^>]*>\s*Confirm/);
    expect(markup).not.toMatch(/<button[^>]*disabled=""[^>]*>\s*Back/);
  });

  it('shows the sentence Hatch gave, as an alert', () => {
    const markup = draw({ phase: 'confirm', pending, sentence: 'HOME would be left with no owner' });

    expect(markup).toMatch(/<p role="alert"[^>]*>HOME would be left with no owner<\/p>/);
  });
});
