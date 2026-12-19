import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { agoPhrase } from '../lib/claim';
import { conversationTitle, runnerGlyphLabel, runnerGlyphOf } from '../lib/conversationLines';
import type { Conversation } from '../types';
import { RunnerGlyph } from './RunnerGlyph';

/** The person's conversations, newest first, each with its runner and that runner's state now. */
export function AssistantList({
  conversations,
  currentId,
  now,
  head,
}: {
  /** Null until the first read answers. */
  conversations: Conversation[] | null;
  currentId?: string;
  now: Date;
  /** What stands beside the heading. */
  head?: ReactNode;
}) {
  return (
    <nav className="hatch-assistant-list" aria-label="Conversations">
      <div className="hatch-assistant-list__head">
        <h2>Conversations</h2>
        {head}
      </div>
      {conversations === null ? (
        <p className="text-muted hatch-assistant-list__none">Loading…</p>
      ) : conversations.length === 0 ? (
        <p className="text-muted hatch-assistant-list__none">No conversations yet.</p>
      ) : (
        <ul className="hatch-assistant-list__rows">
          {conversations.map((c) => (
            <li key={c.id}>
              <Link
                to={`/assistant/${c.id}`}
                className={`hatch-assistant-row${c.id === currentId ? ' hatch-assistant-row--current' : ''}`}
                aria-current={c.id === currentId ? 'page' : undefined}
              >
                <strong className="hatch-assistant-row__title">{conversationTitle(c.title)}</strong>
                <span className="hatch-assistant-row__meta">
                  <RunnerGlyph state={runnerGlyphOf(c.runnerState)} label={runnerGlyphLabel(c.runner, c.runnerState)} />
                  {c.runner} · {agoPhrase(c.updatedAt, now)}
                  {(c.takeover?.state === 'held' || c.takeover?.state === 'returning') && (
                    <span className="hatch-assistant-holds">holds {c.runner}</span>
                  )}
                </span>
              </Link>
            </li>
          ))}
        </ul>
      )}
    </nav>
  );
}
