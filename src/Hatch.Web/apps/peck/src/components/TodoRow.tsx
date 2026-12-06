// The subpath, never the `@hatch/ui` barrel: that one brings the board's
// component styles with it.
import { PECK_MARK_EGG, PECK_MARK_VIEWBOX } from '@hatch/ui/peckMark';
import type { MouseEvent } from 'react';
import type { ShownTodo } from '../keep';
import { ageWords } from '../lib/ageWords';
import { isPlainClick } from '../lib/plainClick';
import { todoPath } from '../lib/route';
import { go, rememberScroll } from '../lib/useRoute';
import { Avatar } from './Avatar';
import { SourceMark } from './SourceMark';

/** The egg with nothing ticked on it yet: the row's own bullet. A drawing, not yet a control (HA-3024). */
function EmptyEgg() {
  return (
    <svg className="peck-row-egg" viewBox={PECK_MARK_VIEWBOX} width={12} height={14.4} aria-hidden="true" focusable="false">
      <path d={PECK_MARK_EGG} fill="none" stroke="currentColor" strokeWidth={1.6} />
    </svg>
  );
}

/** Never the Slack mark's hash: a speech bubble, so the two are told apart. Decoration beside the count it sits next to. */
function CommentsMark() {
  return (
    <svg className="peck-row-comments-mark" viewBox="0 0 16 16" width={14} height={14} aria-hidden="true" focusable="false">
      <path d="M2 3.5h12v7.5H6.5L3 14.5V11H2z" fill="none" stroke="currentColor" strokeWidth={1.3} strokeLinejoin="round" />
    </svg>
  );
}

/**
 * One placed todo in the list, in the order `components/ListScreen.tsx` reads
 * them: the empty egg, the title, who asked, where it came from, how old it
 * is, how many comments it has, and whose it is when it is not the owner's.
 * The whole row is a link to the todo's own page (HA-3028); a modified click
 * is left to the browser, so the row can still be opened in a new tab or copied.
 */
export function TodoRow({ todo, now, ownerName, listKey }: { todo: ShownTodo; now: Date; ownerName?: string; listKey: string }) {
  const asker = todo.askedBy?.name;
  const holder = todo.assignee?.name;
  const hasIt = holder && holder !== ownerName;
  const href = todoPath(listKey, todo.key);

  return (
    <li className="peck-row">
      <EmptyEgg />
      <a
        className="peck-row-body peck-row-link"
        href={href}
        onClick={(event: MouseEvent<HTMLAnchorElement>) => {
          if (!isPlainClick(event)) return;
          event.preventDefault();
          rememberScroll(window.scrollY);
          go(href);
        }}
      >
        <p className="peck-row-title">{todo.title}</p>
        <div className="peck-row-meta">
          {asker && (
            <span className="peck-row-asker">
              <Avatar name={asker} showName small />
            </span>
          )}
          {todo.source && <SourceMark kind={todo.source.kind} className="peck-row-source" />}
          <span className="peck-row-age peck-count">{ageWords(todo.createdAt, now)}</span>
          {todo.comments.length > 0 && (
            <span className="peck-row-comments">
              <CommentsMark />
              {todo.comments.length}
            </span>
          )}
        </div>
        {hasIt && <p className="peck-row-has-it">{holder} has it</p>}
      </a>
    </li>
  );
}
