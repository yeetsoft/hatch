import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { SplitAskedLine, SplitAskedMark } from './SplitAsked';

const marked = {
  splitAskedAt: new Date(Date.now() - 300_000).toISOString(),
  splitAskedQuestion: 'Which terms?',
  splitAskedBy: 'Cass Nebula',
};

describe('SplitAskedMark', () => {
  it('has the sentence on hover, and takes focus to show it', () => {
    const html = renderToStaticMarkup(<SplitAskedMark card={marked} />);

    expect(html).toContain('title="Waiting to be split at: Which terms?"');
    expect(html).toContain('tabindex="0"');
    expect(html).toContain('to be split');
  });

  it('draws nothing where the card is not marked', () => {
    expect(renderToStaticMarkup(<SplitAskedMark card={{}} />)).toBe('');
  });
});

describe('SplitAskedLine', () => {
  const draw = (issue: Parameters<typeof SplitAskedLine>[0]['issue'], onTakeBack?: () => void) =>
    renderToStaticMarkup(<SplitAskedLine issue={issue} onTakeBack={onTakeBack} />);

  it('says the question, who asked and the press that takes it back', () => {
    const html = draw(marked, () => {});

    expect(html).toContain('Waiting to be split at:');
    expect(html).toContain('Which terms?');
    expect(html).toContain('by Cass Nebula.');
    expect(html).toContain('>Take it back<');
  });

  it('says the words with no press to a reader who may not take it back', () => {
    const html = draw(marked);

    expect(html).toContain('Which terms?');
    expect(html).not.toContain('<button');
  });

  it('shows why no runner will take it', () => {
    expect(draw({ ...marked, splitHeld: 'No row splits here.' })).toContain('No row splits here.');
  });

  it('draws nothing where the ticket is not marked', () => {
    expect(draw({}, () => {})).toBe('');
  });
});
