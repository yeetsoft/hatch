import { useCallback } from 'react';
import { Link } from 'react-router-dom';
import { Card, EmptyState, PageHeader } from '@hatch/ui';
import { getStaiff, getStaiffLooks, getStaiffPasses, getStaiffThreads, getWaitingForMe } from '../api/client';
import { StaiffPass } from '../components/StaiffPass';
import {
  correctedWords,
  holdsWords,
  lookAtWords,
  noNotebookWords,
  noPassesWords,
  noWaitingWords,
  quietWords,
  staiffCoversWholeBoard,
  staiffCoversWholeBoardWords,
  staiffTop,
  staiffWhatItIsWords,
  threadSubject,
  timeline,
  waitingShown,
} from '../lib/staiff';
import { useAttentionNow } from '../lib/useAttentionNow';
import { POLL_MS } from '../lib/useAttention';
import { useLoaded } from '../lib/useLoaded';
import { useMe } from '../lib/useMe';
import type { Part, PartLook, PartPassRow, PartThread, WaitingItem } from '../types';

interface StaiffRecord {
  part: Part;
  passes: PartPassRow[];
  looks: PartLook[];
  threads: PartThread[];
  waiting: WaitingItem[];
}

/**
 * What the Chief of Staiff has been doing: whether it is on, what waits on the
 * person reading, what it is watching, and every pass it has made, each opening
 * to what it was given, said and did.
 *
 * Refreshed on the attention control's own interval. The part is the whole
 * board's, so a caller whose scope is narrower is told so in one line and no
 * call is made: the server answers every one of them `404`.
 *
 * Everything a pass wrote is drawn as text. See StaiffPass.
 */
export function StaiffPage() {
  const { me } = useMe();
  const now = useAttentionNow(true);
  const coversWholeBoard = staiffCoversWholeBoard(me);

  const load = useCallback(async (): Promise<StaiffRecord | null> => {
    if (!coversWholeBoard) return null;
    const [part, passes, looks, threads, waiting] = await Promise.all([
      getStaiff(),
      getStaiffPasses(),
      getStaiffLooks(),
      getStaiffThreads(),
      getWaitingForMe(),
    ]);
    return { part, passes, looks, threads, waiting: waiting.items };
  }, [coversWholeBoard]);

  const { data, error } = useLoaded<StaiffRecord | null>(load, { everyMs: POLL_MS });

  const top = staiffTop(data?.part, now);
  const entries = data ? timeline(data.passes, data.looks) : [];
  const waiting = data ? waitingShown(data.waiting) : [];

  return (
    <div className="hatch-page">
      <PageHeader
        title="Chief of Staiff"
        description="How the board's part stands, what waits on you, what it is watching, and every pass it has made."
      />

      {error && <p className="text-danger">{error}</p>}

      {!coversWholeBoard && <p className="hatch-staiff-note">{staiffCoversWholeBoardWords()}</p>}

      {top && (
        <section className="hatch-staiff-section" aria-labelledby="staiff-state">
          <h2 id="staiff-state" className="hatch-staiff-heading">
            {top.headline}
          </h2>
          {top.why && <p className="hatch-staiff-state text-danger">{top.why}</p>}
          {top.lines.length === 0 ? (
            <p className="hatch-staiff-note">{staiffWhatItIsWords()}</p>
          ) : (
            <p className={top.danger ? 'hatch-staiff-state text-danger' : 'hatch-staiff-state'}>{top.lines.join(' · ')}</p>
          )}
        </section>
      )}

      {data && (
        <>
          <section className="hatch-staiff-section" aria-labelledby="staiff-waiting">
            <h2 id="staiff-waiting" className="hatch-staiff-heading">
              What waits on you
            </h2>
            {waiting.length === 0 ? (
              <EmptyState message={noWaitingWords()} />
            ) : (
              <Card flush>
                <ul className="hatch-staiff-rows">
                  {waiting.map((w) => (
                    <li key={`${w.kind}-${w.key ?? w.title}`} className="hatch-staiff-action">
                      <span className="hatch-staiff-title">
                        {w.key ? <Link to={`/issues/${w.key}`}>{w.key}</Link> : null}
                        {w.key ? ' ' : ''}
                        {w.title}
                      </span>
                      <span className="hatch-staiff-meta">
                        {w.do} · {holdsWords(w)}
                      </span>
                    </li>
                  ))}
                </ul>
              </Card>
            )}
          </section>

          <section className="hatch-staiff-section" aria-labelledby="staiff-notebook">
            <h2 id="staiff-notebook" className="hatch-staiff-heading">
              Notebook
            </h2>
            {data.threads.length === 0 ? (
              <EmptyState message={noNotebookWords()} />
            ) : (
              <Card flush>
                <ul className="hatch-staiff-rows">
                  {data.threads.map((t) => {
                    const corrected = correctedWords(t);
                    return (
                      <li key={t.id} className="hatch-staiff-action">
                        <span className="hatch-staiff-title">
                          {t.ticket ? <Link to={`/issues/${t.ticket}`}>{t.ticket}</Link> : threadSubject(t)}
                        </span>
                        <span className="hatch-staiff-meta">Watching: {t.watching}</span>
                        <span className="hatch-staiff-meta">Expects: {t.expects}</span>
                        <span className="hatch-staiff-meta">
                          {lookAtWords(t.lookAt, now)}
                          {corrected ? ` · ${corrected}` : ''}
                        </span>
                      </li>
                    );
                  })}
                </ul>
              </Card>
            )}
          </section>

          <section className="hatch-staiff-section" aria-labelledby="staiff-passes">
            <h2 id="staiff-passes" className="hatch-staiff-heading">
              Passes
            </h2>
            {entries.length === 0 ? (
              <EmptyState message={noPassesWords()} />
            ) : (
              <Card flush>
                <ul className="hatch-staiff-rows">
                  {entries.map((e) =>
                    e.kind === 'pass' ? (
                      <li key={`pass-${e.pass.id}`}>
                        <StaiffPass pass={e.pass} now={now} />
                      </li>
                    ) : (
                      <li key={`look-${e.look.id}`} className="hatch-staiff-action">
                        <span className="hatch-staiff-meta">{quietWords(e.look)}</span>
                      </li>
                    ),
                  )}
                </ul>
              </Card>
            )}
          </section>
        </>
      )}
    </div>
  );
}
