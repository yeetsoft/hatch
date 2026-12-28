import { useCallback, useState } from 'react';
import { Link } from 'react-router-dom';
import { Button, Card, EmptyState, PageHeader } from '@hatch/ui';
import { askStaiffToLook, getStaiff, getStaiffLooks, getStaiffPasses, getStaiffThreads, getWaitingForMe } from '../api/client';
import { StaiffActions } from '../components/StaiffActions';
import { StaiffPass } from '../components/StaiffPass';
import { StaiffSettings } from '../components/StaiffSettings';
import { StaiffThread } from '../components/StaiffThread';
import { StaiffWeeks } from '../components/StaiffWeeks';
import { message } from '../lib/errors';
import { adminSettingEditable } from '../lib/hatchSettings';
import {
  askedWords,
  holdsWords,
  noNotebookWords,
  noPassesWords,
  noWaitingWords,
  quietWords,
  staiffCoversWholeBoard,
  staiffCoversWholeBoardWords,
  staiffTop,
  staiffWhatItIsWords,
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
  const { me, isAdmin } = useMe();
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

  const { data, error, reload } = useLoaded<StaiffRecord | null>(load, { everyMs: POLL_MS });

  const [asking, setAsking] = useState(false);
  const [askError, setAskError] = useState<string | null>(null);

  // A refusal here is a sentence the server wrote - the part is off, or the day's passes are used - and is shown as it came.
  async function askForLook() {
    setAsking(true);
    setAskError(null);
    try {
      await askStaiffToLook();
      reload();
    } catch (err) {
      setAskError(message(err));
    } finally {
      setAsking(false);
    }
  }

  const top = staiffTop(data?.part, now);
  const entries = data ? timeline(data.passes, data.looks) : [];
  const waiting = data ? waitingShown(data.waiting) : [];
  const on = data?.part.state?.on === true;
  const asked = data ? askedWords(data.part, now) : null;

  return (
    <div className="hatch-page">
      <PageHeader
        title="Chief of Staiff"
        description="How the board's part stands, what waits on you, what it is watching, and every pass it has made."
      />

      {error && <p className="text-danger">{error}</p>}

      {!coversWholeBoard && <p className="hatch-staiff-note">{staiffCoversWholeBoardWords()}</p>}

      {/* Its own read, so the chart is there with the part on or off, and is not asked for on the minute. */}
      {coversWholeBoard && <StaiffWeeks />}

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
          {on && (
            <>
              {asked && <p className="hatch-staiff-note">{asked}</p>}
              <div className="hatch-staiff-look">
                <Button loading={asking} disabled={asking} onClick={() => void askForLook()}>
                  Look now
                </Button>
              </div>
              {askError && (
                <p className="hatch-staiff-state text-danger" role="alert">
                  {askError}
                </p>
              )}
            </>
          )}
        </section>
      )}

      {data && on && (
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
                  {data.threads.map((t) => (
                    <li key={t.id}>
                      <StaiffThread thread={t} now={now} reload={() => void reload()} />
                    </li>
                  ))}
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

      {/* Outside the `on` block: a stopped part may have acted alone, and Undo must stay reachable then. */}
      {data && <StaiffActions editable={adminSettingEditable(me, isAdmin)} />}

      {data && (
        <section className="hatch-staiff-section" aria-labelledby="staiff-settings">
          <h2 id="staiff-settings" className="hatch-staiff-heading">
            Settings
          </h2>
          <Card>
            <StaiffSettings
              part={data.part}
              editable={adminSettingEditable(me, isAdmin)}
              reload={() => void reload()}
            />
          </Card>
        </section>
      )}
    </div>
  );
}
