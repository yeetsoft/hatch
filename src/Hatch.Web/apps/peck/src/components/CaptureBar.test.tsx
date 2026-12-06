import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { CAPTURE_SOURCE } from '../lib/captureLine';
import { CaptureView } from './CaptureBar';

const draw = (text: string, error: string | null = null) =>
  renderToStaticMarkup(<CaptureView text={text} error={error} onType={() => {}} onSubmit={() => {}} />);

describe('<CaptureView>', () => {
  it('is a form of one text input, never a textarea, and a submit button', () => {
    const markup = draw('');

    expect(markup).toContain('<form class="peck-capture-bar"');
    expect(markup).toContain('type="text"');
    expect(markup).not.toContain('<textarea');
    expect(markup).toContain('type="submit"');
  });

  it('has a placeholder and a name for the field and the button', () => {
    const markup = draw('');

    expect(markup).toContain('placeholder="Add a todo"');
    expect(markup).toContain('aria-label="Add a todo"');
    expect(markup).toContain('aria-label="Add"');
  });

  it('shows what was typed, left as typed', () => {
    expect(draw('  Buy seed  ')).toContain('value="  Buy seed  "');
  });

  it('says nothing of an error where there is none', () => {
    const markup = draw('Buy seed');

    expect(markup).not.toContain('role="alert"');
    expect(markup).not.toContain('aria-invalid');
  });

  it('puts a refused line’s sentence in an alert under the field, and ties it to the field', () => {
    const markup = draw('x', 'Too long.');

    expect(markup).toContain('role="alert"');
    expect(markup).toContain('>Too long.<');
    expect(markup).toContain('aria-invalid="true"');
    expect(markup).toMatch(/aria-describedby="([^"]+)"[\s\S]*<p id="\1"/);
    expect(markup.indexOf('peck-capture-row')).toBeLessThan(markup.indexOf('role="alert"'));
  });
});

describe('a todo made from the bar', () => {
  it('has the source kind other; meeting mode sets meeting instead', () => {
    expect(CAPTURE_SOURCE).toEqual({ kind: 'other' });
  });
});

describe('the names offered under the bar', () => {
  const drawWith = (suggestions?: string[]) =>
    renderToStaticMarkup(<CaptureView text="@" error={null} onType={() => {}} onSubmit={() => {}} suggestions={suggestions} onPick={() => {}} />);

  it('draws each name as a button with its avatar, in the order given, above the line', () => {
    const markup = drawWith(['Mary Hale', 'Theo']);

    expect(markup.indexOf('Mary Hale')).toBeLessThan(markup.indexOf('Theo'));
    expect(markup.match(/<button type="button" class="peck-capture-name"/g)).toHaveLength(2);
    expect(markup.match(/class="peck-avatar peck-avatar--small"/g)).toHaveLength(2);
    expect(markup).toContain('>M</span>');
    expect(markup.indexOf('peck-capture-names')).toBeLessThan(markup.indexOf('peck-capture-row'));
  });

  it.each([undefined, []])('draws nothing without names (%j)', (suggestions) => {
    expect(drawWith(suggestions)).not.toContain('peck-capture-names');
  });
});
