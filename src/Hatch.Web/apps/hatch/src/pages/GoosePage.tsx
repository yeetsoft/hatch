import { useCallback } from 'react';
import { Card, EmptyState, PageHeader } from '@hatch/ui';
import { getGooseActions, getGooseFindings, getGooseRuns } from '../api/client';
import { GooseAction } from '../components/GooseAction';
import { GooseFinding } from '../components/GooseFinding';
import { GooseRun } from '../components/GooseRun';
import {
  closedFindings,
  findingsOpenAt,
  gooseStateWords,
  noActionsWords,
  noClosedFindingsWords,
  noOpenFindingsWords,
  noRunsWords,
  openFindings,
  runsCoverWholeBoard,
  runsCoverWholeBoardWords,
  runsNewestFirst,
} from '../lib/goose';
import { useAttentionContext } from '../lib/useAttentionContext';
import { useAttentionNow } from '../lib/useAttentionNow';
import { POLL_MS } from '../lib/useAttention';
import { useLoaded } from '../lib/useLoaded';
import { useMe } from '../lib/useMe';
import type { GooseAction as Action, GooseFinding as Finding, GooseRun as Run } from '../types';

interface GooseRecord {
  actions: Action[];
  runs: Run[];
  findings: Finding[];
}

/**
 * What the goose has been doing: whether it is running, what is open, what the
 * board did by itself, its runs newest first, and what has closed.
 *
 * Refreshed on the attention control's own interval. A caller whose scope is
 * narrower reads the findings of their projects and no runs - a run holds what
 * was seen across the whole board - so the runs are not asked for, and one line
 * says why they are missing. What the board did is asked of every caller: the
 * server answers it for the runners and projects the caller reaches.
 */
export function GoosePage() {
  const { attention, reload: reloadAttention } = useAttentionContext();
  const { me } = useMe();
  const now = useAttentionNow(true);

  // A caller not yet answered, or the nobody a key is, asks for the runs: the
  // server answers a narrowed caller an empty list, so nothing leaks either way.
  const coversWholeBoard = runsCoverWholeBoard(me);

  const load = useCallback(async (): Promise<GooseRecord> => {
    const [findings, actions, runs] = await Promise.all([
      getGooseFindings(),
      getGooseActions(),
      coversWholeBoard ? getGooseRuns() : Promise.resolve([]),
    ]);
    return { findings, actions, runs };
  }, [coversWholeBoard]);

  const { data, error, reload } = useLoaded<GooseRecord>(load, { everyMs: POLL_MS });

  const state = gooseStateWords(attention?.goose, now);
  const open = data ? openFindings(data.findings) : [];
  const closed = data ? closedFindings(data.findings) : [];
  const runs = data ? runsNewestFirst(data.runs) : [];

  const filed = () => {
    void reload();
    void reloadAttention();
  };

  return (
    <div className="hatch-page">
      <PageHeader title="Goose" description="What the goose has been doing: what is open, what the board did, its runs, and what has closed." />

      {error && <p className="text-danger">{error}</p>}

      {state && (
        <p className={attention?.goose?.stopped ? 'hatch-goose-state text-danger' : 'hatch-goose-state'}>{state}</p>
      )}

      {data && (
        <>
          <section className="hatch-goose-section" aria-labelledby="goose-open">
            <h2 id="goose-open" className="hatch-goose-heading">
              Open findings
            </h2>
            {open.length === 0 ? (
              <EmptyState message={noOpenFindingsWords()} />
            ) : (
              <Card flush>
                <ul className="hatch-goose-rows">
                  {open.map((f) => (
                    <li key={f.id}>
                      <GooseFinding finding={f} now={now} refreshed={data} onFiled={filed} />
                    </li>
                  ))}
                </ul>
              </Card>
            )}
          </section>

          <section className="hatch-goose-section" aria-labelledby="goose-actions">
            <h2 id="goose-actions" className="hatch-goose-heading">
              What the board did
            </h2>
            {data.actions.length === 0 ? (
              <EmptyState message={noActionsWords()} />
            ) : (
              <Card flush>
                <ul className="hatch-goose-rows">
                  {data.actions.map((a) => (
                    <li key={`${a.kind}-${a.at}-${a.runner ?? a.issueKey}`}>
                      <GooseAction action={a} now={now} />
                    </li>
                  ))}
                </ul>
              </Card>
            )}
          </section>

          <section className="hatch-goose-section" aria-labelledby="goose-runs">
            <h2 id="goose-runs" className="hatch-goose-heading">
              Runs
            </h2>
            {!coversWholeBoard ? (
              <p className="hatch-goose-note">{runsCoverWholeBoardWords()}</p>
            ) : runs.length === 0 ? (
              <EmptyState message={noRunsWords()} />
            ) : (
              <Card flush>
                <ul className="hatch-goose-rows">
                  {runs.map((r) => (
                    <li key={r.id}>
                      <GooseRun run={r} open={findingsOpenAt(data.findings, r)} now={now} />
                    </li>
                  ))}
                </ul>
              </Card>
            )}
          </section>

          <section className="hatch-goose-section" aria-labelledby="goose-closed">
            <h2 id="goose-closed" className="hatch-goose-heading">
              Closed findings
            </h2>
            {closed.length === 0 ? (
              <EmptyState message={noClosedFindingsWords()} />
            ) : (
              <Card flush>
                <ul className="hatch-goose-rows">
                  {closed.map((f) => (
                    <li key={f.id}>
                      <GooseFinding finding={f} now={now} refreshed={data} onFiled={filed} />
                    </li>
                  ))}
                </ul>
              </Card>
            )}
          </section>
        </>
      )}
    </div>
  );
}
