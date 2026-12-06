import { marked } from 'marked';
import DOMPurify from 'dompurify';

/**
 * A comment's text, rendered to sanitized HTML, safe to hand to
 * `dangerouslySetInnerHTML`. The same pair `apps/hatch` and `apps/site` use;
 * a comment is stored raw, so nothing that arrives from the database is
 * trusted markup.
 */
export function renderMarkdown(source: string): string {
  return DOMPurify.sanitize(marked.parse(source, { async: false }));
}
