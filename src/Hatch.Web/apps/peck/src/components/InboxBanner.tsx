import { isPlainClick } from '../lib/plainClick';
import { sortPath } from '../lib/route';
import { go } from '../lib/useRoute';

/**
 * Above the list, while the person's own inbox holds anything: the count on
 * an accent tile, "To sort", and a button that opens Sort. Says nothing of
 * how long the list is, and draws nothing with an empty inbox (HA-3027).
 */
export function InboxBanner({ listKey, count }: { listKey: string; count: number }) {
  if (count === 0) return null;

  const href = sortPath(listKey);

  return (
    <div className="peck-inbox-banner">
      <span className="peck-inbox-banner-count peck-count" aria-hidden="true">
        {count}
      </span>
      <p className="peck-inbox-banner-text">To sort</p>
      <a
        className="peck-button peck-inbox-banner-button"
        href={href}
        aria-label={`Sort: ${count} ${count === 1 ? 'todo' : 'todos'} to sort`}
        onClick={(event) => {
          if (!isPlainClick(event)) return;
          event.preventDefault();
          go(href);
        }}
      >
        Sort
      </a>
    </div>
  );
}
