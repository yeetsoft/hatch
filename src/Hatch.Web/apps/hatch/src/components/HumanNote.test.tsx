import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { HumanNote } from './HumanNote';
import { hasSentence, minutesDraft, minutesOf, oneLine, withPart } from '../lib/humanNote';

const render = (over: Partial<Parameters<typeof HumanNote>[0]> = {}) =>
  renderToStaticMarkup(<HumanNote note={null} error={null} onSave={() => {}} {...over} />);

describe('HumanNote', () => {
  it('says nobody has written what to do where there is no sentence', () => {
    expect(render()).toContain('Nobody has written what to do');
    expect(render({ note: { do: null, minutes: 20, with: null } })).toContain('Nobody has written what to do');
    expect(render({ note: { do: 'Write the letter.', minutes: null, with: null } })).not.toContain('Nobody has written');
  });

  it('draws three fields holding the saved note', () => {
    const html = render({ note: { do: 'Write the letter.', minutes: 20, with: 'Letters' } });
    expect(html).toContain('value="Write the letter."');
    expect(html).toContain('value="20"');
    expect(html).toContain('value="Letters"');
    expect(html.match(/<input/g)).toHaveLength(3);
  });

  it('caps each box at the length the API accepts', () => {
    const html = render();
    expect(html).toContain('maxLength="300"');
    expect(html).toContain('maxLength="60"');
    expect(html).toContain('min="1"');
    expect(html).toContain('max="480"');
  });

  it("shows the API's refusal verbatim", () => {
    const sentence = 'what to do is at most 300 characters';
    expect(render({ error: sentence })).toContain(`<p class="text-danger">${sentence}</p>`);
    expect(render()).not.toContain('text-danger');
  });
});

describe('the note helpers', () => {
  it('cleans a sentence the way the server does', () => {
    expect(oneLine('  Write\n  to   them. ')).toBe('Write to them.');
    expect(oneLine('   ')).toBe('');
  });

  it('reads minutes, blank for none', () => {
    expect(minutesDraft(null)).toBe('');
    expect(minutesDraft(25)).toBe('25');
    expect(minutesOf('')).toBeNull();
    expect(minutesOf(' 25 ')).toBe(25);
    expect(Number.isNaN(minutesOf('x'))).toBe(true);
  });

  it('lays one part over the note the ticket holds', () => {
    expect(withPart(null, { minutes: 5 })).toEqual({ do: null, minutes: 5, with: null });
    expect(withPart({ do: 'a', minutes: 5, with: 'b' }, { do: null })).toEqual({ do: null, minutes: 5, with: 'b' });
  });

  it('counts a sentence only when there is one', () => {
    expect(hasSentence(null)).toBe(false);
    expect(hasSentence({ do: '', minutes: 3, with: null })).toBe(false);
    expect(hasSentence({ do: 'x', minutes: null, with: null })).toBe(true);
  });
});
