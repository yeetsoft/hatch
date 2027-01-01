import { useState } from 'react';
import { Link } from 'react-router-dom';
import { Button } from '@hatch/ui';
import {
  approvedHeldEmptyWords,
  ballotRowWords,
  buildIconTone,
  buildIconWords,
  contributionsHeldEmptyWords,
  deadlockedEmptyWords,
  findingWords,
  gooseStoppedWords,
  heldAtProjectLineEmptyWords,
  humanWorkEmptyWords,
  humanWorkFromWords,
  landingHeldEmptyWords,
  noCodeHeldEmptyWords,
  questionEmptyWords,
  reviewEmptyWords,
  reviewWordsCarryAFact,
  runnerCapacityEmptyWords,
  runnerCapacityWords,
  staiffStoppedWords,
  stalledEmptyWords,
  stalledWords,
  trainStalledReasonWords,
  trainStalledWords,
  unelectedDriverActWords,
  unelectedDriverWords,
  trunkBuildEmptyWords,
  trunkBuildHead,
  trunkIconTone,
  trunkIconWords,
  waitingOnARunnerEmptyWords,
} from '../lib/attention';
import { lastSuccessWords } from '../lib/backup';
import { BOARD } from '../lib/nav';
import { OPEN_TRAINS_AT, scopedPath } from '../lib/scope';
import { useScope } from '../lib/useScope';
import { playbookFileWords } from '../lib/mergeCheck';
import { pullRequestWords } from '../lib/pullRequest';
import { AttentionSection } from './AttentionFold';
import { FindingBugDialog } from './FindingBugDialog';
import { TrunkBuildBugDialog } from './TrunkBuildBugDialog';
import type { Attention, AttentionFinding, TrunkBuild } from '../types';

/**
 * The build icon: a plain dot, coloured and named for one of the three build
 * states. No behaviour of its own - it sits inside the row's own link, so a
 * click anywhere, icon included, opens the pull request.
 */
function BuildIcon({ state }: { state: string }) {
  const words = buildIconWords(state);

  return (
    <svg
      className={`hatch-attention-icon hatch-attention-icon-${buildIconTone(state)}`}
      viewBox="0 0 12 12"
      role="img"
      aria-label={words}
      focusable="false"
    >
      <title>{words}</title>
      <circle cx="6" cy="6" r="5" fill="currentColor" />
    </svg>
  );
}

/** The up-to-date icon: the same plain dot, coloured and named for whether the branch holds the trunk. */
function TrunkIcon({ holdsTrunk, trunk }: { holdsTrunk: boolean | null; trunk: string | null }) {
  const words = trunkIconWords(holdsTrunk, trunk);

  return (
    <svg
      className={`hatch-attention-icon hatch-attention-icon-${trunkIconTone(holdsTrunk)}`}
      viewBox="0 0 12 12"
      role="img"
      aria-label={words}
      focusable="false"
    >
      <title>{words}</title>
      <circle cx="6" cy="6" r="5" fill="currentColor" />
    </svg>
  );
}

/**
 * One failing trunk: the trunk and repository as the runner reported them, the
 * short sha, every failing check as a link, and either the button that files
 * a bug or the bug already filed.
 *
 * A container and not one anchor, unlike every other row here - several of
 * its links and its button each need their own click, where a pull request or
 * a question row is one destination the whole row goes to.
 */
function TrunkBuildRow({ build, onFiled }: { build: TrunkBuild; onFiled: () => void }) {
  const [open, setOpen] = useState(false);

  return (
    <div className="hatch-attention-row hatch-attention-row-plain">
      <span className="hatch-attention-row-head">
        <span className="hatch-attention-key">{trunkBuildHead(build)}</span>
        <span className="hatch-attention-sha">{build.sha.slice(0, 10)}</span>
      </span>

      <span className="hatch-attention-checks">
        {build.failing.map((check, i) => (
          <span key={check.name}>
            {i > 0 && ', '}
            {/* Out of Hatch and into the forge, so a new tab - the panel
                somebody was reading should still be here when they come back. */}
            {check.url ? (
              <a href={check.url} target="_blank" rel="noreferrer noopener">
                {check.name}
              </a>
            ) : (
              check.name
            )}
          </span>
        ))}
      </span>

      <span className="hatch-attention-row-actions">
        {build.bugIssueKey ? (
          <Link to={`/issues/${build.bugIssueKey}`}>{build.bugIssueKey}</Link>
        ) : (
          <Button variant="primary" onClick={() => setOpen(true)}>
            File a bug
          </Button>
        )}
      </span>

      <TrunkBuildBugDialog open={open} buildId={build.id} projectKey={build.projectKey} onClose={() => setOpen(false)} onFiled={onFiled} />
    </div>
  );
}

/**
 * One goose finding: the row that links to the issue, or the project's board
 * when the finding is about the project, and beside it either the button that
 * files a bug or the bug already filed.
 *
 * The row is the link, and the goose page's link and the bug's own link or
 * button sit beside it, never inside it: an anchor never holds an anchor, nor a
 * button.
 */
function FindingRow({ finding: f, now, onFiled }: { finding: AttentionFinding; now: Date; onFiled: () => void }) {
  const [open, setOpen] = useState(false);

  return (
    <>
      <Link
        className="hatch-attention-row"
        to={f.issueKey ? `/issues/${f.issueKey}` : scopedPath(BOARD, f.projectKey ? [f.projectKey] : [])}
      >
        <span className="hatch-attention-row-head">
          {(f.issueKey ?? f.projectKey) && <span className="hatch-attention-key">{f.issueKey ?? f.projectKey}</span>}
          <span className="hatch-attention-waited">{findingWords(f, now)}</span>
        </span>
        <span className="hatch-attention-files" title={f.sentence}>
          {f.sentence}
        </span>
      </Link>

      <span className="hatch-attention-row-actions hatch-attention-bug">
        {/* The goose's page, where this finding is read in full. A link of its
            own beside the row's, for the same reason the bug's is. */}
        <Link to="/goose">Goose</Link>
        {f.bugIssueKey ? (
          <Link to={`/issues/${f.bugIssueKey}`}>{f.bugIssueKey}</Link>
        ) : (
          <Button variant="primary" onClick={() => setOpen(true)}>
            File a bug
          </Button>
        )}
      </span>

      {!f.bugIssueKey && (
        <FindingBugDialog open={open} findingId={f.id} projectKey={f.projectKey} onClose={() => setOpen(false)} onFiled={onFiled} />
      )}
    </>
  );
}

/**
 * The Human half of what the loop is waiting on a person for: what the goose
 * found, trunk builds that fail, a backup that needs attention, stalled merge
 * trains, deadlocked
 * issues, questions to answer, pull requests to review, pull requests
 * approved but not merging, issues landed but not done, issues finished with
 * no code, projects short on runner capacity, issues waiting on a runner -
 * in that order. What the goose found leads because it is what the loop has
 * itself judged wrong, and a goose that has stopped is the first of it; a
 * failing trunk follows because it blocks every merge, and the rest follow in
 * the order somebody would work through them.
 *
 * Exported alone, no outer heading and no `.hatch-attention-group` wrapper, so
 * its caller - the bar's `AttentionPanel`, beside the Agent group it draws
 * itself - can wrap it in its own (HA-279 removed the board's own "Waiting on
 * you" section, the other caller this once shared the contract with).
 * AttentionHuman.test.tsx still pins the no-wrapper shape, so it stays this
 * way rather than folding back into the panel.
 */
export function AttentionHuman({
  attention,
  now,
  reload,
  startOpen,
}: {
  attention: Attention | null;
  now: Date;
  /** Re-reads the attention, so a row that just filed a bug shows its key for everybody drawing this. */
  reload: () => Promise<void>;
  /** Starts every empty section open rather than folded, so a static-markup test can see its empty words with no press. */
  startOpen?: boolean;
}) {
  const reviews = attention?.reviews ?? [];
  const questions = attention?.questions ?? [];
  /* The Ballot also holds parked questions - a split nobody has seen, a day that has
     come - which are not among `questions`: only this row and its section count them. */
  const onBallot = questions.length + (attention?.parkedOnBallot ?? 0);
  const ballot = ballotRowWords(onBallot);
  const trunkBuilds = attention?.trunkBuilds ?? [];
  const approvedHeld = attention?.approvedHeld ?? [];
  const landingHeld = attention?.landingHeld ?? [];
  const noCodeHeld = attention?.noCodeHeld ?? [];
  const contributionsHeld = attention?.contributionsHeld ?? [];
  const deadlocked = attention?.deadlocked ?? [];
  const waitingOnARunner = attention?.waitingOnARunner ?? [];
  const heldAtProjectLine = attention?.heldAtProjectLine ?? [];
  const humanWork = attention?.humanWork ?? [];
  const runnerCapacity = attention?.runnerCapacity ?? [];
  const trainStalled = attention?.trainStalled ?? [];
  /* A stalled train's row opens the merge trains dialog on the board, in the scope the person already has. */
  const scope = useScope();
  const unelectedDrivers = attention?.unelectedDrivers ?? [];
  const stalled = attention?.stalled ?? [];
  const stallResumeSeconds = attention?.stallResumeSeconds ?? 0;
  const backup = attention?.backup ?? null;
  const findings = attention?.findings ?? [];
  const goose = attention?.goose ?? null;
  const gooseStopped = goose?.stopped === true;
  const part = attention?.part ?? null;
  const partStopped = part?.stopped === true;

  return (
    <>
      {/* Drawn like Stalled merge trains: no empty state, so a quiet goose with
          nothing found leaves nothing here. A stopped goose is the first row,
          since nothing below it can be trusted to be current. */}
      {(findings.length > 0 || (goose !== null && gooseStopped) || (part !== null && partStopped)) && (
        <section className="hatch-attention-section">
          <h3 className="hatch-attention-heading">Findings</h3>

          <ul className="hatch-attention-rows">
            {goose !== null && gooseStopped && (
              <li>
                <Link className="hatch-attention-row" to="/goose">
                  <span className="hatch-attention-row-head">
                    <span className="hatch-attention-key">The goose</span>
                  </span>
                  <span className="hatch-attention-files" title={gooseStoppedWords(goose, now)}>
                    {gooseStoppedWords(goose, now)}
                  </span>
                </Link>
              </li>
            )}
            {part !== null && partStopped && (
              <li>
                <Link className="hatch-attention-row" to="/staiff">
                  <span className="hatch-attention-row-head">
                    <span className="hatch-attention-key">The Chief of Staiff</span>
                  </span>
                  <span className="hatch-attention-files" title={staiffStoppedWords(part)}>
                    {staiffStoppedWords(part)}
                  </span>
                </Link>
              </li>
            )}
            {findings.map((f) => (
              <li key={f.id}>
                <FindingRow finding={f} now={now} onFiled={() => void reload()} />
              </li>
            ))}
          </ul>
        </section>
      )}

      <AttentionSection title="Trunk builds that fail" rows={trunkBuilds.length} startOpen={startOpen}>
        {trunkBuilds.length === 0 ? (
          <p className="hatch-attention-empty">{trunkBuildEmptyWords()}</p>
        ) : (
          <ul className="hatch-attention-rows">
            {trunkBuilds.map((t) => (
              <li key={t.id}>
                <TrunkBuildRow build={t} onFiled={() => void reload()} />
              </li>
            ))}
          </ul>
        )}
      </AttentionSection>

      {/* Next, since a database with no copy outranks everything under it.
          Unlike Waiting on a runner it has no empty state: a healthy or
          unconfigured install must see nothing at all. */}
      {backup && (
        <section className="hatch-attention-section">
          <h3 className="hatch-attention-heading">Backups</h3>

          <ul className="hatch-attention-rows">
            <li>
              {/* This tab, and to Settings: the folder is fixed there. */}
              <Link className="hatch-attention-row" to="/settings">
                <span className="hatch-attention-row-head">
                  <span className="hatch-attention-key">Backups</span>
                </span>
                {/* nowrap and ellipsis, and a failure is a free-form error: the title keeps the whole of it reachable. */}
                <span className="hatch-attention-files" title={backup.sentence}>
                  {backup.sentence}
                </span>
                <span className="hatch-attention-files">{lastSuccessWords(backup)}</span>
              </Link>
            </li>
          </ul>
        </section>
      )}

      {trainStalled.length > 0 && (
        <section className="hatch-attention-section">
          <h3 className="hatch-attention-heading">Stalled merge trains</h3>

          <ul className="hatch-attention-rows">
            {trainStalled.map((t) => {
              const reason = trainStalledReasonWords(t);
              return (
                <li key={t.projectKey}>
                  <Link
                    className="hatch-attention-row"
                    to={scopedPath(BOARD, scope.keys)}
                    state={{ [OPEN_TRAINS_AT]: t.projectKey }}
                  >
                    <span className="hatch-attention-row-head">
                      <span className="hatch-attention-key">{t.headKey}</span>
                      <span className="hatch-attention-title">{t.projectName}</span>
                    </span>
                    {/* nowrap and ellipsis, and two runner names are long: the title keeps the whole sentence reachable. */}
                    <span className="hatch-attention-files" title={trainStalledWords(t)}>
                      {trainStalledWords(t)}
                    </span>
                    {reason !== null && (
                      <span className="hatch-attention-files" title={t.reason ?? undefined}>
                        {reason}
                      </span>
                    )}
                  </Link>
                </li>
              );
            })}
          </ul>
        </section>
      )}

      {unelectedDrivers.length > 0 && (
        <section className="hatch-attention-section">
          <h3 className="hatch-attention-heading">Unelected drivers</h3>

          <ul className="hatch-attention-rows">
            {unelectedDrivers.map((u) => (
              <li key={u.projectKey}>
                <Link
                  className="hatch-attention-row"
                  to={u.issueKey ? `/issues/${u.issueKey}` : scopedPath(BOARD, [u.projectKey])}
                >
                  <span className="hatch-attention-row-head">
                    {u.issueKey && <span className="hatch-attention-key">{u.issueKey}</span>}
                    <span className="hatch-attention-title">{u.projectName}</span>
                  </span>
                  {/* nowrap and ellipsis, and two runner names are long: the title keeps the whole sentence reachable. */}
                  <span className="hatch-attention-files" title={unelectedDriverWords(u)}>
                    {unelectedDriverWords(u)}
                  </span>
                  <span className="hatch-attention-files">{unelectedDriverActWords(u, now)}</span>
                </Link>
              </li>
            ))}
          </ul>
        </section>
      )}

      <AttentionSection title="Deadlocked" rows={deadlocked.length} startOpen={startOpen}>
        {deadlocked.length === 0 ? (
          <p className="hatch-attention-empty">{deadlockedEmptyWords()}</p>
        ) : (
          <ul className="hatch-attention-rows">
            {deadlocked.map((d) => (
              <li key={d.key}>
                <Link className="hatch-attention-row" to={`/issues/${d.key}`}>
                  <span className="hatch-attention-row-head">
                    <span className="hatch-attention-key">{d.key}</span>
                    <span className="hatch-attention-title">{d.title}</span>
                  </span>
                  <span className="hatch-attention-files">{d.sentence}</span>
                </Link>
              </li>
            ))}
          </ul>
        )}
      </AttentionSection>

      <AttentionSection title="Questions to answer" rows={onBallot} startOpen={startOpen}>
        {onBallot === 0 ? (
          <p className="hatch-attention-empty">{questionEmptyWords()}</p>
        ) : (
          <ul className="hatch-attention-rows">
            <li>
              {/* The Ballot is the place to answer: every waiting question
                  under its issue, with the options it was asked with. This
                  tab, so the panel closes behind it like any other row. */}
              <Link className="hatch-attention-row hatch-attention-row-call" to="/ballot">
                <span className="hatch-attention-row-head">
                  <span className="hatch-attention-call">{ballot.call}</span>
                  <span className="hatch-attention-waited">{ballot.count}</span>
                </span>
              </Link>
            </li>
            {questions.map((q) => (
              <li key={q.id}>
                {/* An entry is the way to one issue, not a place to answer.
                    Answering from the panel is out of scope on purpose. */}
                <Link className="hatch-attention-row hatch-attention-row-quiet" to={`/issues/${q.issueKey}`}>
                  <span className="hatch-attention-row-head">
                    <span className="hatch-attention-key">{q.issueKey}</span>
                  </span>
                  <span className="hatch-attention-question">{q.body}</span>
                </Link>
              </li>
            ))}
          </ul>
        )}
      </AttentionSection>

      {/* Issues a person does themselves. Each row is the whole link, and the
          section draws no pill: it lights the control only. */}
      <AttentionSection title="Human work" rows={humanWork.length} startOpen={startOpen}>
        {humanWork.length === 0 ? (
          <p className="hatch-attention-empty">{humanWorkEmptyWords()}</p>
        ) : (
          <ul className="hatch-attention-rows">
            {humanWork.map((h) => {
              const from = humanWorkFromWords(h.from);
              return (
                <li key={h.key}>
                  <Link className="hatch-attention-row" to={`/issues/${h.key}`}>
                    <span className="hatch-attention-row-head">
                      <span className="hatch-attention-key">{h.key}</span>
                      <span className="hatch-attention-title">{h.title}</span>
                    </span>
                    {from !== null && <span className="hatch-attention-files">{from}</span>}
                  </Link>
                </li>
              );
            })}
          </ul>
        )}
      </AttentionSection>

      <AttentionSection title="Stalled issues" rows={stalled.length} startOpen={startOpen}>
        {stalled.length === 0 ? (
          <p className="hatch-attention-empty">{stalledEmptyWords()}</p>
        ) : (
          <ul className="hatch-attention-rows">
            {stalled.map((s) => (
              <li key={s.key}>
                <Link className="hatch-attention-row" to={`/issues/${s.key}`}>
                  <span className="hatch-attention-row-head">
                    <span className="hatch-attention-key">{s.key}</span>
                    <span className="hatch-attention-title">{s.title}</span>
                  </span>
                  {s.stalledWhy && <span className="hatch-attention-files">{s.stalledWhy}</span>}
                  <span className="hatch-attention-files">{stalledWords(s, stallResumeSeconds, now)}</span>
                </Link>
              </li>
            ))}
          </ul>
        )}
      </AttentionSection>

      <AttentionSection
        title="Pull requests to review"
        rows={reviews.length}
        fact={reviewWordsCarryAFact(attention)}
        startOpen={startOpen}
      >
        {reviews.length === 0 ? (
          <p className="hatch-attention-empty">{reviewEmptyWords(attention)}</p>
        ) : (
          <ul className="hatch-attention-rows">
            {reviews.map((r) => (
              <li key={r.key}>
                {/* Out of Hatch and into a different tool, so a new tab and a
                    plain anchor - the board somebody was reading should still
                    be here when they come back. The same call PullRequestLink
                    makes, for the same reason. */}
                <a
                  className="hatch-attention-row"
                  href={r.pullRequestUrl}
                  title={r.pullRequestUrl}
                  target="_blank"
                  rel="noreferrer noopener"
                >
                  <span className="hatch-attention-row-head">
                    <span className="hatch-attention-key">{r.key}</span>
                    <span className="hatch-attention-title">{r.title}</span>
                    <span className="hatch-attention-row-icons">
                      <BuildIcon state={r.buildState} />
                      <TrunkIcon holdsTrunk={r.holdsTrunk} trunk={r.trunk} />
                    </span>
                  </span>
                  {/* Drawn the way the issue page's chip draws it: the noise
                      off the front, nothing parsed out of the path. Hatch has
                      no opinion about whose forge an operator uses. */}
                  <span className="hatch-attention-url">{pullRequestWords(r.pullRequestUrl)}</span>
                  {r.playbookFilePath && (
                    <span className="hatch-attention-files">{playbookFileWords(r.playbookFilePath)}</span>
                  )}
                </a>
              </li>
            ))}
          </ul>
        )}
      </AttentionSection>

      <AttentionSection title="Approved, not merging" rows={approvedHeld.length} startOpen={startOpen}>
        {approvedHeld.length === 0 ? (
          <p className="hatch-attention-empty">{approvedHeldEmptyWords()}</p>
        ) : (
          <ul className="hatch-attention-rows">
            {approvedHeld.map((h) => (
              <li key={h.key}>
                {/* This tab, and to the issue: the fix - moving it back to
                    review - happens there, not on the forge. */}
                <Link className="hatch-attention-row" to={`/issues/${h.key}`}>
                  <span className="hatch-attention-row-head">
                    <span className="hatch-attention-key">{h.key}</span>
                    <span className="hatch-attention-title">{h.title}</span>
                  </span>
                  <span className="hatch-attention-files">{h.sentence}</span>
                </Link>
              </li>
            ))}
          </ul>
        )}
      </AttentionSection>

      <AttentionSection title="Landed, not done" rows={landingHeld.length} startOpen={startOpen}>
        {landingHeld.length === 0 ? (
          <p className="hatch-attention-empty">{landingHeldEmptyWords()}</p>
        ) : (
          <ul className="hatch-attention-rows">
            {landingHeld.map((h) => (
              <li key={h.key}>
                <Link className="hatch-attention-row" to={`/issues/${h.key}`}>
                  <span className="hatch-attention-row-head">
                    <span className="hatch-attention-key">{h.key}</span>
                    <span className="hatch-attention-title">{h.title}</span>
                  </span>
                  <span className="hatch-attention-files">{h.sentence}</span>
                </Link>
              </li>
            ))}
          </ul>
        )}
      </AttentionSection>

      <AttentionSection title="Finished with no code" rows={noCodeHeld.length} startOpen={startOpen}>
        {noCodeHeld.length === 0 ? (
          <p className="hatch-attention-empty">{noCodeHeldEmptyWords()}</p>
        ) : (
          <ul className="hatch-attention-rows">
            {noCodeHeld.map((h) => (
              <li key={h.key}>
                <Link className="hatch-attention-row" to={`/issues/${h.key}`}>
                  <span className="hatch-attention-row-head">
                    <span className="hatch-attention-key">{h.key}</span>
                    <span className="hatch-attention-title">{h.title}</span>
                  </span>
                  <span className="hatch-attention-files">{h.reason}</span>
                </Link>
              </li>
            ))}
          </ul>
        )}
      </AttentionSection>

      <AttentionSection title="Contributions runners will not work" rows={contributionsHeld.length} startOpen={startOpen}>
        {contributionsHeld.length === 0 ? (
          <p className="hatch-attention-empty">{contributionsHeldEmptyWords()}</p>
        ) : (
          <ul className="hatch-attention-rows">
            {contributionsHeld.map((h) => (
              <li key={h.key}>
                {/* Two places to go, so no single link wraps the row: the key
                    to the issue, the pull request out to the forge in a new
                    tab - the fix is a person's, on the branch itself. */}
                <div className="hatch-attention-row hatch-attention-row-plain">
                  <span className="hatch-attention-row-head">
                    <Link className="hatch-attention-key" to={`/issues/${h.key}`}>
                      {h.key}
                    </Link>
                    <span className="hatch-attention-title">{h.title}</span>
                  </span>
                  <a
                    className="hatch-attention-url"
                    href={h.pullRequestUrl}
                    title={h.pullRequestUrl}
                    target="_blank"
                    rel="noreferrer noopener"
                  >
                    {pullRequestWords(h.pullRequestUrl)}
                  </a>
                  <span className="hatch-attention-files">{h.sentence}</span>
                  {h.originInstance && h.originKey && (
                    <span className="hatch-attention-checks">
                      mirrored from {h.originInstance}'s {h.originKey}
                    </span>
                  )}
                </div>
              </li>
            ))}
          </ul>
        )}
      </AttentionSection>

      <AttentionSection title="Runner capacity" rows={runnerCapacity.length} startOpen={startOpen}>
        {runnerCapacity.length === 0 ? (
          <p className="hatch-attention-empty">{runnerCapacityEmptyWords()}</p>
        ) : (
          <ul className="hatch-attention-rows">
            {runnerCapacity.map((row) => (
              <li key={row.projectKey}>
                <div className="hatch-attention-row hatch-attention-row-plain">
                  <span className="hatch-attention-row-head">
                    <span className="hatch-attention-key">{row.projectKey}</span>
                  </span>
                  <span className="hatch-attention-files">{runnerCapacityWords(row)}</span>
                  <span className="hatch-attention-checks">
                    {row.keys.map((key, i) => (
                      <span key={key}>
                        {i > 0 && ', '}
                        <Link to={`/issues/${key}`}>{key}</Link>
                      </span>
                    ))}
                  </span>
                </div>
              </li>
            ))}
          </ul>
        )}
      </AttentionSection>

      {/* The only one a person fixes by changing a runner, not the panel.
          Folds the same as every other section here when it has nothing to
          show - "always drawn" now means the heading, not the empty state. */}
      <AttentionSection title="Waiting on a runner" rows={waitingOnARunner.length} startOpen={startOpen}>
        {waitingOnARunner.length === 0 ? (
          <p className="hatch-attention-empty">{waitingOnARunnerEmptyWords()}</p>
        ) : (
          <>
            <ul className="hatch-attention-rows">
              {waitingOnARunner.map((w) => (
                <li key={w.key}>
                  <Link className="hatch-attention-row" to={`/issues/${w.key}`}>
                    <span className="hatch-attention-row-head">
                      <span className="hatch-attention-key">{w.key}</span>
                      <span className="hatch-attention-title">{w.title}</span>
                    </span>
                    <span className="hatch-attention-files">{`in ${w.move} - ${w.missing}`}</span>
                  </Link>
                </li>
              ))}
            </ul>
            {/* Once, and outside every row: each row is already a link, and an
                anchor inside an anchor is invalid. */}
            <Link className="hatch-attention-row" to="/runners">
              <span className="hatch-attention-files">See the Runners page</span>
            </Link>
          </>
        )}
      </AttentionSection>

      {/* The press is on the issue, not here: set the level there, or move it.
          Each row is the whole link, so there is no bottom link. */}
      <AttentionSection title="Waiting on another project's approver" rows={heldAtProjectLine.length} startOpen={startOpen}>
        {heldAtProjectLine.length === 0 ? (
          <p className="hatch-attention-empty">{heldAtProjectLineEmptyWords()}</p>
        ) : (
          <ul className="hatch-attention-rows">
            {heldAtProjectLine.map((h) => (
              <li key={h.key}>
                <Link className="hatch-attention-row" to={`/issues/${h.key}`}>
                  <span className="hatch-attention-row-head">
                    <span className="hatch-attention-key">{h.key}</span>
                    <span className="hatch-attention-title">{h.title}</span>
                  </span>
                  <span className="hatch-attention-files" title={h.sentence}>{h.sentence}</span>
                </Link>
              </li>
            ))}
          </ul>
        )}
      </AttentionSection>
    </>
  );
}
