import { Link } from 'react-router-dom';
import { actionHeadWords, actionPressWords, actionStateWords } from '../lib/goose';
import { runnerPath } from '../lib/claim';
import type { GooseAction as Action } from '../types';

/**
 * One thing the board did by itself, with the link to where it is undone: a
 * standing pause to its runner's page, where *Lift pause* is; an open question
 * to its ticket, where the answer buttons are. An ended pause or an answered
 * question links to the same place, named by the runner or the key alone.
 *
 * A plain row, not `GooseRow`: there is nothing to open.
 */
export function GooseAction({ action: a, now }: { action: Action; now: Date }) {
  const press = actionPressWords(a);
  const isPause = a.kind === 'pause';
  const to = isPause ? runnerPath(a.runner ?? '') : `/issues/${a.issueKey ?? ''}`;
  const name = isPause ? (a.runner ?? '') : (a.issueKey ?? '');

  return (
    <div className="hatch-goose-bar">
      <div className="hatch-goose-action">
        <span className="hatch-goose-title">{actionHeadWords(a, now)}</span>
        <span className="hatch-goose-meta">{[actionStateWords(a, now), a.where].filter((w) => w).join(' · ')}</span>
        {a.line && <p className="hatch-goose-note">{a.line}</p>}
        {!isPause && a.issueTitle && <p className="hatch-goose-note">{a.issueTitle}</p>}
      </div>
      <span className="hatch-goose-actions">
        <Link to={to}>{press ?? name}</Link>
      </span>
    </div>
  );
}
