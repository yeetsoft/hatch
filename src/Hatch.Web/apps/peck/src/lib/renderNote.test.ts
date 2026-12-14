import { describe, expect, it, vi } from 'vitest';

// `renderMarkdown` wraps DOMPurify, which needs a real `window`: stood in for with the markdown alone, as the sanitizing is not under test.
vi.mock('./renderMarkdown', async () => {
  const { marked } = await import('marked');
  return { renderMarkdown: (source: string) => marked.parse(source, { async: false }) };
});

const { renderNote } = await import('./renderNote');

const door = { key: 'HA-12' };
const link = (key: string, shown = key) => `<a class="peck-ticket-link" href="/issues/${key}" target="_blank" rel="noopener noreferrer">${shown}</a>`;

describe('renderNote', () => {
  it('makes a key that names one of the tickets a link to it', () => {
    expect(renderNote('Fixed HA-12 today', [door])).toBe(`<p>Fixed ${link('HA-12')} today</p>\n`);
  });

  it('links a key in whatever case it was typed, keeping the case as written', () => {
    expect(renderNote('Fixed ha-12 and Ha-12', [door])).toBe(`<p>Fixed ${link('HA-12', 'ha-12')} and ${link('HA-12', 'Ha-12')}</p>\n`);
  });

  it('links each time the key is named, and each ticket', () => {
    expect(renderNote('HA-12, HA-9, HA-12', [door, { key: 'HA-9' }])).toBe(`<p>${link('HA-12')}, ${link('HA-9')}, ${link('HA-12')}</p>\n`);
  });

  it('leaves a key that names no ticket of the session as text', () => {
    expect(renderNote('Fixed HA-99', [door])).toBe('<p>Fixed HA-99</p>\n');
  });

  it('leaves every key as text where the session names none, or only one the reader may not see', () => {
    expect(renderNote('Fixed HA-12', [])).toBe('<p>Fixed HA-12</p>\n');
    expect(renderNote('Fixed HA-12', [{ key: '' }])).toBe('<p>Fixed HA-12</p>\n');
  });

  it('leaves a key in code as it is, a span or a block', () => {
    expect(renderNote('Ran `HA-12` here', [door])).toBe('<p>Ran <code>HA-12</code> here</p>\n');
    expect(renderNote('```\nHA-12\n```', [door])).toBe('<pre><code>HA-12\n</code></pre>\n');
  });

  it('links a key beside code, and leaves the code after it alone', () => {
    expect(renderNote('HA-12 `HA-12` HA-12', [door])).toBe(`<p>${link('HA-12')} <code>HA-12</code> ${link('HA-12')}</p>\n`);
  });

  it('leaves a key inside a markdown link as it is', () => {
    expect(renderNote('[see HA-12](https://example.com/x)', [door])).toBe('<p><a href="https://example.com/x">see HA-12</a></p>\n');
  });

  it('links a key inside emphasis and a list', () => {
    expect(renderNote('- **HA-12**', [door])).toBe(`<ul>\n<li><strong>${link('HA-12')}</strong></li>\n</ul>\n`);
  });

  it('does not read part of a word, a longer key or a number with a leading zero as a key', () => {
    expect(renderNote('xHA-12 HA-123 HA-012 HA-12x', [door])).toBe('<p>xHA-12 HA-123 HA-012 HA-12x</p>\n');
  });

  it('does not touch a key in a tag attribute', () => {
    const html = renderNote('![HA-12](https://example.com/a.png "about HA-12") HA-12', [door]);

    expect(html).toContain('alt="HA-12" title="about HA-12"');
    expect(html.match(/peck-ticket-link/g)).toHaveLength(1);
  });

  it('gives the same markup for the same text and keys', () => {
    expect(renderNote('HA-12', [door])).toBe(renderNote('HA-12', [{ key: 'ha-12' }]));
  });
});
