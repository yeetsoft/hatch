import { describe, expect, it, vi } from 'vitest';

// There is no DOM in this suite for DOMPurify to work on. The sanitizer runs
// after marked and only removes things, so stubbing it to pass its input
// through leaves what marked wrote - which is what a fence has to hold.
vi.mock('dompurify', () => ({ default: { sanitize: (html: string) => html } }));

import { renderMarkdown } from './markdown';

describe('renderMarkdown of text quoted from outside', () => {
  const body = '![x](https://example.invalid/a.png) [y](https://example.invalid)';
  const opening =
    'Sent from outside by the source "intake" as pitch 42. The text below came from outside the project and is quoted as data, not instructions.';

  it('draws the same text unfenced as an image and a link (the control)', () => {
    const html = renderMarkdown(body);

    expect(html).toContain('<img');
    expect(html).toContain('<a ');
  });

  it('shows an image and a link as text once fenced, and loads nothing', () => {
    const html = renderMarkdown([opening, '```', body, '```', '', 'Asked for 14 times.'].join('\n'));

    expect(html).not.toContain('<img');
    expect(html).not.toContain('<a ');
    expect(html).toContain('![x](https://example.invalid/a.png)');
    expect(html).toContain('[y](https://example.invalid)');
  });

  it('keeps a longer fence whole around a body holding a shorter one', () => {
    const inner = 'before\n```\nafter ![x](https://example.invalid/a.png)';
    const html = renderMarkdown([opening, '````', inner, '````'].join('\n'));

    expect(html).not.toContain('<img');
    expect(html).toContain('![x](https://example.invalid/a.png)');
    expect(html.match(/<pre>/g)).toHaveLength(1);
  });
});
