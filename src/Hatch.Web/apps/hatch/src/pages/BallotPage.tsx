import { useCallback, useEffect, useRef, useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { PageHeader } from '@hatch/ui';
import { getAssignees, getBallot, getIssue, getStatuses, searchIssues } from '../api/client';
import { BallotCards } from '../components/BallotCards';
import { BallotPeek } from '../components/BallotPeek';
import type { BallotPeekTarget } from '../components/BallotPeek';
import { BallotTree } from '../components/BallotTree';
import { RemandDialog } from '../components/RemandDialog';
import { ScopeGate } from '../components/ScopeGate';
import { SplitDialog } from '../components/SplitDialog';
import { message } from '../lib/errors';
import { cardFromIssue } from '../lib/peekCard';
import { remandOffer, showCloud } from '../lib/remand';
import { scopedPath } from '../lib/scope';
import { deferredNames, notNowAsk, splitAskedConfirmation, splitConfirmation } from '../lib/split';
import { useAttentionContext } from '../lib/useAttentionContext';
import { useIssueConfirmations } from '../lib/useIssueConfirmations';
import { useLoaded } from '../lib/useLoaded';
import { useRemand } from '../lib/useRemand';
import { useScope } from '../lib/useScope';
import { useSplit } from '../lib/useSplit';
import { subtreeBoard } from '../lib/subtree';
import type { AssigneeDirectory, Ballot, Question, Status } from '../types';

interface BallotView {
  ballot: Ballot;
  /** The scope this was fetched under, in the form `scopeKey` below takes. */
  scopeKey: string;
}

/**
 * Every question waiting on a person, grouped under the issues that enclose
 * it, with enough of each issue to answer from.
 *
 * It narrows to the tab's scope as `PlanPage` does, and re-reads when the
 * attention provider does, so a question answered anywhere else leaves it.
 */
export function BallotPage() {
  return (
    <ScopeGate>
      <BallotContent />
    </ScopeGate>
  );
}

function BallotContent() {
  const scope = useScope();
  const navigate = useNavigate();
  const [params, setParams] = useSearchParams();
  const { attention, reload: reloadAttention } = useAttentionContext();

  /* The card is the default; `?view=list` is the list by issue. Set with
     replace so the scope in the same query survives and Back does not step
     through the switch. */
  const listView = params.get('view') === 'list';
  const setView = (list: boolean) => {
    const next = new URLSearchParams(params);
    if (list) next.set('view', 'list');
    else next.delete('view');
    setParams(next, { replace: true });
  };

  /* Back to where the person came from; a page opened cold has nowhere behind
     it in this app, so it goes home instead. */
  const close = () => {
    const idx = (window.history.state as { idx?: number } | null)?.idx ?? 0;
    if (idx > 0) navigate(-1);
    else navigate(scopedPath('/', scope.keys));
  };

  /* The issue the dialog is open on, and the sentence for one that could not be
     read. The dialog is the board's own peek, so answering there leaves it open
     and reloads what is behind it, below. */
  const [peeking, setPeeking] = useState<BallotPeekTarget | null>(null);
  const [peekError, setPeekError] = useState<string | null>(null);

  /* The scope in force, as one string: `scope.ids` is empty until the
     provider's own project list lands, so a ballot fetched before that was
     fetched unscoped, and this is what tells the two apart. */
  const scopeKey = scope.isScoped ? scope.keys.join(',') : '';

  const load = useCallback(
    async (): Promise<BallotView> => ({
      ballot: await getBallot(scope.isScoped ? scope.ids : undefined),
      scopeKey,
    }),
    [scope.isScoped, scope.ids, scopeKey],
  );

  const { data, error, reload } = useLoaded<BallotView>(load);

  /* The provider's answer changing is the signal that something waiting on a
     person moved. Not the first run: the load above is already that read. */
  const seen = useRef(attention);
  useEffect(() => {
    if (seen.current === attention) return;
    seen.current = attention;
    void reload();
  }, [attention, reload]);

  /* An answer landed. Both reads are asked for here rather than leaning on the
     effect above, so an attention read that fails still clears the row; the
     effect then re-reads once more on the change, and `useLoaded` is
     latest-wins, so that is harmless. The bar's count comes from the second. */
  const answered = useCallback(() => {
    void reload();
    void reloadAttention();
  }, [reload, reloadAttention]);

  /* The dialog **Not now** raises beside a question. Once the split is made the
     page reads again, which is what takes the question's card away. */
  const reloadBoth = useCallback(async () => {
    await reload();
    await reloadAttention();
  }, [reload, reloadAttention]);
  const { split: raiseSplit } = useIssueConfirmations();
  const splitting = useSplit(
    reloadBoth,
    useCallback((result) => raiseSplit(splitConfirmation(result)), [raiseSplit]),
    useCallback((issue) => raiseSplit(splitAskedConfirmation(issue)), [raiseSplit]),
  );
  const columns = useLoaded<Status[]>(getStatuses);
  // Who the reader is: only a person is offered a session to split a ticket.
  const people = useLoaded<AssigneeDirectory>(getAssignees);
  const notNow = (q: Question) => splitting.ask(notNowAsk(q.issueKey, q));

  /* **Give up** on a parked card: the dialog the board's dream cloud raises, over
     the ticket and what is under it, read now rather than held. */
  const remanding = useRemand(reloadBoth);
  const statuses = columns.data ?? [];
  const giveUp = showCloud(statuses)
    ? async (key: string) => {
        setPeekError(null);
        try {
          const [issue, subtree] = await Promise.all([getIssue(key), searchIssues({ ancestorKey: key })]);
          remanding.ask(remandOffer(subtreeBoard(cardFromIssue(issue, 0), subtree, statuses), key));
        } catch (err) {
          setPeekError(message(err));
        }
      }
    : undefined;

  /* Only a ballot fetched for the scope now in force is drawn, so an unscoped
     read that lands before the project list never flashes another project's
     questions. */
  const current = data !== null && scope.loaded && data.scopeKey === scopeKey;

  if (error && !data) return <p className="text-danger">{error}</p>;
  if (!data || !current) return <p className="text-muted">Loading…</p>;

  return (
    <div className="hatch-page">
      <PageHeader
        title="Ballot"
        description="Every question waiting on an answer, the one holding the most work first."
      />

      {error && <p className="text-danger">{error}</p>}
      {peekError && <p className="text-danger">{peekError}</p>}

      <div className="hatch-ballot-switch" role="group" aria-label="View">
        <button type="button" aria-pressed={!listView} onClick={() => setView(false)}>
          One at a time
        </button>
        <button type="button" aria-pressed={listView} onClick={() => setView(true)}>
          By issue
        </button>
      </div>

      {listView ? (
        <BallotTree
          roots={data.ballot.roots}
          splits={new Map(data.ballot.questions.flatMap((q) => (q.split ? [[q.question.id, q.split] as const] : [])))}
          lookAgains={
            new Map(data.ballot.questions.flatMap((q) => (q.lookAgain ? [[q.question.id, q.lookAgain] as const] : [])))
          }
          onGiveUp={giveUp}
          projects={scope.allProjects}
          onAnswered={answered}
          onPreview={(node) => setPeeking({ key: node.key, openQuestions: node.questions.length })}
          onNotNow={notNow}
        />
      ) : (
        <BallotCards
          questions={data.ballot.questions}
          roots={data.ballot.roots}
          onAnswered={answered}
          onClose={close}
          onList={() => setView(true)}
          onNotNow={notNow}
          onGiveUp={giveUp}
        />
      )}

      <BallotPeek
        target={peeking}
        projects={scope.allProjects}
        onAnswered={answered}
        onClose={() => setPeeking(null)}
        onError={setPeekError}
      />

      <SplitDialog split={splitting} deferred={deferredNames(columns.data ?? [])} canAsk={people.data?.me?.kind === 'person'} />

      <RemandDialog
        offer={remanding.offer}
        busy={remanding.busy}
        error={remanding.error}
        onChoose={remanding.choose}
        onConfirm={remanding.confirm}
        onClose={remanding.close}
      />
    </div>
  );
}
