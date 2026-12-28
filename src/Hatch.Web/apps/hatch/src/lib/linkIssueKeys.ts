/**
 * Issue keys in a rendered answer, made into links.
 *
 * Works over the sanitized HTML as text. Only a key of a project this board has
 * is linked, so `UTF-8` is left alone, and nothing inside a link, a code span, a
 * code block or a tag's own attributes is touched.
 */

const SKIPPED = new Set(['a', 'code', 'pre']);

export function linkIssueKeys(html: string, projectKeys: readonly string[], href: (key: string) => string): string {
  const keys = projectKeys.filter((key) => /^[A-Za-z][A-Za-z0-9]*$/.test(key));
  if (keys.length === 0) return html;

  const pattern = new RegExp(`(?<![\\w\\-/.#])(?:${keys.join('|')})-\\d+(?![\\w\\-]|\\.\\w)`, 'g');
  let depth = 0;

  return html
    .split(/(<(?:[^>"']|"[^"]*"|'[^']*')*>)/)
    .map((part, index) => {
      // The capture group puts each tag at an odd index.
      if (index % 2 === 1) {
        const tag = /^<(\/?)([a-zA-Z0-9]+)/.exec(part);
        if (tag && SKIPPED.has(tag[2].toLowerCase())) depth = Math.max(0, depth + (tag[1] ? -1 : 1));
        return part;
      }
      if (depth > 0) return part;
      return part.replace(pattern, (key) => `<a href="${href(key)}" data-issue-key="${key}">${key}</a>`);
    })
    .join('');
}
