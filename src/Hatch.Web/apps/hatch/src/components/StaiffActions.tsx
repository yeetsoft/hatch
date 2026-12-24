import { useCallback, useState } from 'react';
import { Link } from 'react-router-dom';
import { Button, Card, EmptyState, Field } from '@hatch/ui';
import {
  getStaiffActions,
  getStaiffProposals,
  pressStaiffProposal,
  putStaiffLevel,
  undoStaiffProposal,
} from '../api/client';
import { agoWords } from '../lib/goose';
import { message } from '../lib/errors';
import {
  countsWords,
  endedWords,
  expiresWords,
  levelChoices,
  levelSetWords,
  levelWords,
  noDoneAloneWords,
  noKindsWords,
  noProposalsWords,
  noUndoWords,
  pressRefusal,
  refusalEnded,
} from '../lib/staiff';
import { useAttentionNow } from '../lib/useAttentionNow';
import { POLL_MS } from '../lib/useAttention';
import { useLoaded } from '../lib/useLoaded';
import type { PartAction, PartProposal } from '../types';

/* What the part may do, and what came of it. Every text here - a title, a reason, a sentence the server wrote -
   is a React child and nothing else: a proposal carries what a pass read from strangers, and none of it is
   read as markup. Nothing is counted here: the numbers are the server's. */

interface ActionsRecord {
  actions: PartAction[];
  open: PartProposal[];
  doneAlone: PartProposal[];
}

/**
 * The section as the page draws it: reads its own record, on the page's interval, and hands it to
 * {@link StaiffActionsView}. `editable` says whether the caller may set a level, as the settings form does.
 */
export function StaiffActions({ editable }: { editable: boolean }) {
  const now = useAttentionNow(true);
  const load = useCallback(async (): Promise<ActionsRecord> => {
    const [actions, open, doneAlone] = await Promise.all([
      getStaiffActions(),
      getStaiffProposals(),
      getStaiffProposals('done-alone'),
    ]);
    return { actions, open, doneAlone };
  }, []);
  const { data, error, reload } = useLoaded<ActionsRecord>(load, { everyMs: POLL_MS });

  return (
    <section className="hatch-staiff-section" aria-labelledby="staiff-actions">
      <h2 id="staiff-actions" className="hatch-staiff-heading">
        What it may do
      </h2>
      {error && !data && <p className="text-danger">{error}</p>}
      {data && (
        <StaiffActionsView
          actions={data.actions}
          open={data.open}
          doneAlone={data.doneAlone}
          editable={editable}
          now={now}
          reload={() => reload()}
        />
      )}
    </section>
  );
}

/** Rows by their creation, oldest first or newest first, the id breaking a tie. */
const byCreated = (a: PartProposal, b: PartProposal, newestFirst: boolean): number => {
  const order = Date.parse(a.createdAt) - Date.parse(b.createdAt) || a.id - b.id;
  return newestFirst ? -order : order;
};

/**
 * The section's body, pure of any read so a test can draw it: the kinds, what waits for a press, and what the
 * part did alone. A row somebody pressed is kept on screen as the server left it, even after a reading no longer
 * lists it, so the sentence it ended with is there to read until the page is loaded again.
 */
export function StaiffActionsView({
  actions,
  open,
  doneAlone,
  editable,
  now,
  reload,
}: {
  actions: PartAction[];
  open: PartProposal[];
  doneAlone: PartProposal[];
  editable: boolean;
  now: Date;
  reload: () => unknown;
}) {
  const [keptOpen, setKeptOpen] = useState<Record<number, PartProposal>>({});
  const [keptAlone, setKeptAlone] = useState<Record<number, PartProposal>>({});

  const openShown = [...open, ...Object.values(keptOpen).filter((k) => !open.some((o) => o.id === k.id))].sort((a, b) =>
    byCreated(a, b, false),
  );
  const aloneShown = [...doneAlone, ...Object.values(keptAlone).filter((k) => !doneAlone.some((o) => o.id === k.id))].sort(
    (a, b) => byCreated(a, b, true),
  );

  return (
    <>
      <h3 className="hatch-staiff-label">Kinds of action</h3>
      {actions.length === 0 ? (
        <EmptyState message={noKindsWords()} />
      ) : (
        <Card flush>
          <ul className="hatch-staiff-rows">
            {actions.map((a) => (
              <li key={a.kind}>
                <KindRow action={a} editable={editable} now={now} reload={reload} />
              </li>
            ))}
          </ul>
        </Card>
      )}

      <h3 className="hatch-staiff-label">Waiting for a press</h3>
      {openShown.length === 0 ? (
        <EmptyState message={noProposalsWords()} />
      ) : (
        <Card flush>
          <ul className="hatch-staiff-rows">
            {openShown.map((p) => (
              <li key={p.id}>
                <ProposalRow
                  proposal={p}
                  now={now}
                  from="open"
                  keep={(k) => setKeptOpen((m) => ({ ...m, [k.id]: k }))}
                  reload={reload}
                />
              </li>
            ))}
          </ul>
        </Card>
      )}

      <h3 className="hatch-staiff-label">Done alone in the last 30 days</h3>
      {aloneShown.length === 0 ? (
        <EmptyState message={noDoneAloneWords()} />
      ) : (
        <Card flush>
          <ul className="hatch-staiff-rows">
            {aloneShown.map((p) => (
              <li key={p.id}>
                <ProposalRow
                  proposal={p}
                  now={now}
                  from="done-alone"
                  keep={(k) => setKeptAlone((m) => ({ ...m, [k.id]: k }))}
                  reload={reload}
                />
              </li>
            ))}
          </ul>
        </Card>
      )}
    </>
  );
}

/**
 * One kind: its words, its level, who set it and when, and what came of it in 30 days. An admin changes the
 * level in place and it saves on change; anybody else reads it as text. A kind with no undo offers nothing above
 * `propose`, and says why.
 */
function KindRow({
  action,
  editable,
  now,
  reload,
}: {
  action: PartAction;
  editable: boolean;
  now: Date;
  reload: () => unknown;
}) {
  const [saving, setSaving] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  async function save(level: string) {
    setSaving(level);
    setError(null);
    try {
      await putStaiffLevel(action.kind, level);
      // Held until the reading is back, so the control never shows the old level between the save and it.
      await reload();
    } catch (err) {
      setError(message(err));
    } finally {
      setSaving(null);
    }
  }

  const level = saving ?? action.level;
  const whyNot = noUndoWords(action);

  return (
    <div className="hatch-staiff-action">
      <span className="hatch-staiff-title">
        {action.words} <span className="hatch-staiff-kind">{action.kind}</span>
      </span>
      {editable ? (
        <Field label="Level" hint={whyNot ?? undefined} error={error ?? undefined}>
          <select
            className="hatch-staiff-level"
            value={level}
            disabled={saving !== null}
            aria-label={`Level of ${action.words}`}
            onChange={(e) => void save(e.target.value)}
          >
            {levelChoices(action).map((l) => (
              <option key={l} value={l}>
                {l}
              </option>
            ))}
          </select>
        </Field>
      ) : (
        <span className="hatch-staiff-meta">Level: {action.level}</span>
      )}
      <span className="hatch-staiff-meta">{levelWords(level)}</span>
      {!editable && whyNot && <span className="hatch-staiff-meta">{whyNot}</span>}
      <span className="hatch-staiff-meta">{levelSetWords(action, now)}</span>
      <span className="hatch-staiff-meta">Last 30 days: {countsWords(action.last30Days)}</span>
    </div>
  );
}

/**
 * One proposal, open or done alone. An open one has its action's own words and **No**; one the part did alone has
 * **Undo**. The answer is shown on the row as the server gave it: a refusal is the server's sentence, and the row
 * stays as it was or ends as the server's own state for it says. An answered row keeps its sentence on screen.
 */
function ProposalRow({
  proposal,
  now,
  from,
  keep,
  reload,
}: {
  proposal: PartProposal;
  now: Date;
  from: 'open' | 'done-alone';
  keep: (p: PartProposal) => void;
  reload: () => unknown;
}) {
  const [ended, setEnded] = useState<PartProposal | null>(null);
  const [note, setNote] = useState<{ text: string; refused: boolean } | null>(null);
  const [busy, setBusy] = useState(false);

  const shown = ended ?? proposal;
  const live = shown.state === from;

  async function answer(call: () => ReturnType<typeof undoStaiffProposal>) {
    setBusy(true);
    setNote(null);
    try {
      const result = await call();
      setEnded(result.proposal);
      keep(result.proposal);
      setNote({ text: endedWords(result.proposal), refused: false });
      void reload();
    } catch (err) {
      const refusal = pressRefusal(err);
      setNote({ text: refusal.sentence, refused: true });
      if (refusal.proposal && refusalEnded(refusal, from)) {
        setEnded(refusal.proposal);
        keep(refusal.proposal);
        void reload();
      }
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="hatch-staiff-bar hatch-staiff-proposal">
      <div className="hatch-staiff-action">
        <span className="hatch-staiff-title">{shown.sentence}</span>
        {shown.ticket !== null && (
          <span className="hatch-staiff-meta">
            <Link to={`/issues/${shown.ticket}`}>{shown.ticket}</Link> {shown.title}
          </span>
        )}
        <span className="hatch-staiff-meta">Why: {shown.reason}</span>
        <span className="hatch-staiff-meta">
          {from === 'open'
            ? live
              ? expiresWords(shown.expiresAt, now)
              : 'No longer open'
            : !live
              ? 'No longer done alone'
              : shown.endedAt
                ? `Done ${agoWords(shown.endedAt, now)}${shown.endedBy ? ` by ${shown.endedBy}` : ''}`
                : 'Done by the part'}
        </span>
        {note && (
          <p className={note.refused ? 'hatch-staiff-state text-danger' : 'hatch-staiff-state'} role={note.refused ? 'alert' : 'status'}>
            {note.text}
          </p>
        )}
      </div>
      {live && (
        <span className="hatch-staiff-actions">
          {from === 'open' ? (
            <>
              <Button
                variant="primary"
                disabled={busy}
                onClick={() => void answer(() => pressStaiffProposal(proposal.id, 'do'))}
              >
                {shown.words}
              </Button>
              <Button disabled={busy} onClick={() => void answer(() => pressStaiffProposal(proposal.id, 'no'))}>
                No
              </Button>
            </>
          ) : (
            <Button disabled={busy} onClick={() => void answer(() => undoStaiffProposal(proposal.id))}>
              Undo
            </Button>
          )}
        </span>
      )}
    </div>
  );
}
