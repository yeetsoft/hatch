import type { MouseEvent } from 'react';
import { isPlainClick } from '../lib/plainClick';
import { timePath } from '../lib/route';
import { go } from '../lib/useRoute';

/**
 * The way to the Time page. A link, so copy-link and open-in-new-tab still work; only a plain click opens it in
 * place. Drawn like **Report** in a list's masthead, and given `className` where it stands elsewhere.
 */
export function TimeLink({ className = 'peck-list-report' }: { className?: string }) {
  const href = timePath();
  return (
    <a
      className={className}
      href={href}
      onClick={(event: MouseEvent<HTMLAnchorElement>) => {
        if (!isPlainClick(event)) return;
        event.preventDefault();
        go(href);
      }}
    >
      Time
    </a>
  );
}
