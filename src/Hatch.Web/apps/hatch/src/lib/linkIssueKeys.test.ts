import { describe, expect, it } from 'vitest';
import { linkIssueKeys } from './linkIssueKeys';

const href = (key: string) => `/issues/${key}`;
const link = (key: string) => `<a href="/issues/${key}" data-issue-key="${key}">${key}</a>`;
const run = (html: string, keys = ['DEMO', 'AB']) => linkIssueKeys(html, keys, href);

describe('linkIssueKeys', () => {
  it('links the keys of known projects', () => {
    expect(run('<p>See DEMO-12, and AB-3.</p>')).toBe(`<p>See ${link('DEMO-12')}, and ${link('AB-3')}.</p>`);
    expect(run('<li>(DEMO-1)</li>')).toBe(`<li>(${link('DEMO-1')})</li>`);
  });

  it('leaves what only looks like a key alone', () => {
    const html = '<p>UTF-8 XDEMO-1 demo-2 DEMO-3a DEMO-4-fix a/DEMO-5 DEMO-6.md</p>';
    expect(run(html)).toBe(html);
  });

  it('touches nothing inside a link, a code span, a code block or a tag', () => {
    const html =
      '<p><a href="/x/DEMO-1" title="DEMO-2 > this">DEMO-3</a> <code>DEMO-4</code></p><pre><code>DEMO-5</code>\nDEMO-6</pre>';
    expect(run(html)).toBe(html);
    expect(run(`${html}<p>DEMO-7</p>`)).toBe(`${html}<p>${link('DEMO-7')}</p>`);
  });

  it('links nothing while no project is known', () => {
    expect(run('<p>DEMO-12</p>', [])).toBe('<p>DEMO-12</p>');
  });
});
