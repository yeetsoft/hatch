import { Link } from 'react-router-dom';
import { Button, ProjectMark } from '@hatch/ui';
import { LookAgainDue } from './LookAgainDue';
import { LookBackPresses } from './LookBackPresses';
import { Asked } from './OpenQuestions';
import { SplitUnseen } from './SplitUnseen';
import { TypeBadge } from './TypeBadge';
import { questionEmptyWords } from '../lib/attention';
import { keepOption, programAnswer, settledWords } from '../lib/ballotCards';
import { appHref } from '../lib/basename';
import { renderMarkdown } from '../lib/markdown';
import { projectLogoUrl } from '../lib/projectLogo';
import { fromQuestion } from '../lib/questions';
import { scopedPath } from '../lib/scope';
import { useScope } from '../lib/useScope';
import { useStandalone } from '../lib/viewport';
import type { BallotLookAgain, BallotNode, BallotSplit, Project, Question } from '../types';

/**
 * The ballot's drawing, apart from the page that fetches it, so it can be read
 * as static markup with no router-less DOM to run it in.
 *
 * Every issue on the ballot is a container: what it is, then the questions
 * waiting on it, then the issues below it drawn the same way. The indent comes
 * from the recursion - each level wraps its children in one nested box with one
 * step of padding, as the Plan page does, so "one step per level" is a fact
 * about the markup rather than a depth anybody counts.
 */
export function BallotTree({
  roots,
  splits,
  lookAgains,
  projects,
  onAnswered,
  onPreview,
  onNotNow,
  onGiveUp,
}: {
  roots: BallotNode[];
  /** The splits nobody has seen, by question id: each such question says who parked what. */
  splits?: ReadonlyMap<number, BallotSplit>;
  /** The parked tickets whose day has come, by question id: each such question draws Later and Give up. */
  lookAgains?: ReadonlyMap<number, BallotLookAgain>;
  /** Every project, for each node's mark; a key naming none is drawn as letters. */
  projects: Project[];
  /** An answer landed: the page re-reads, and the question leaves. */
  onAnswered: () => void;
  /** Preview was pressed on an issue: the page opens the peek over the ballot. */
  onPreview: (node: BallotNode) => void;
  /** **Not now** was pressed beside a question. */
  onNotNow?: (question: Question) => void;
  /** **Give up** was pressed, for the ticket with the day. */
  onGiveUp?: (key: string) => void;
}) {
  if (roots.length === 0) return <p className="hatch-attention-empty">{questionEmptyWords()}</p>;

  return (
    <div className="hatch-ballot">
      {roots.map((root) => (
        <BallotBranch
          key={root.key}
          node={root}
          splits={splits}
          lookAgains={lookAgains}
          projects={projects}
          onAnswered={onAnswered}
          onPreview={onPreview}
          onNotNow={onNotNow}
          onGiveUp={onGiveUp}
          top
        />
      ))}
    </div>
  );
}

function BallotBranch({
  node,
  splits,
  lookAgains,
  projects,
  onAnswered,
  onPreview,
  onNotNow,
  onGiveUp,
  top = false,
}: {
  node: BallotNode;
  splits?: ReadonlyMap<number, BallotSplit>;
  lookAgains?: ReadonlyMap<number, BallotLookAgain>;
  projects: Project[];
  onAnswered: () => void;
  onPreview: (node: BallotNode) => void;
  onNotNow?: (question: Question) => void;
  onGiveUp?: (key: string) => void;
  top?: boolean;
}) {
  const project = projects.find((p) => p.key === node.projectKey) ?? null;
  const standalone = useStandalone();
  const { keys } = useScope();

  return (
    <section className={`hatch-ballot-node${top ? ' top' : ''}`}>
      <header className="hatch-ballot-head">
        <ProjectMark
          size="md"
          letters={node.projectKey}
          color={project?.color ?? null}
          icon={project?.icon ?? null}
          logoUrl={project ? projectLogoUrl(project) : null}
          title={project?.name ?? node.projectKey}
        />
        <TypeBadge type={node.type} />
        <Link to={`/issues/${node.key}`} className="hatch-ballot-key">
          {node.key}
        </Link>
        <span className="hatch-ballot-title">{node.title}</span>
        <span className="hatch-ballot-actions">
          <Button onClick={() => onPreview(node)}>Preview</Button>
          {/* An anchor, not a <Link>, and not in the installed app: the same
              two reasons as the peek's own "New tab" (components/IssuePeek.tsx). */}
          {!standalone && (
            <a
              href={appHref(scopedPath(`/issues/${node.key}`, keys))}
              target="_blank"
              rel="noreferrer noopener"
            >
              Open in new tab ↗
            </a>
          )}
        </span>
      </header>

      {/* Text, never markdown: it is the description's first lines as written,
          cut mid-sentence, and a half-open fence or list would draw wrong. */}
      {node.excerpt && <p className="hatch-ballot-excerpt">{node.excerpt}</p>}

      {node.questions.length > 0 && (
        <ul className="hatch-question-list">
          {node.questions.map((q) => {
            const split = splits?.get(q.id);
            const lookAgain = lookAgains?.get(q.id);
            const parked = Boolean(split || lookAgain);
            return (
              <Asked
                key={q.id}
                issueKey={q.issueKey}
                question={fromQuestion(q)}
                pictures={node.pictures}
                onAnswered={onAnswered}
                onLeveled={onAnswered}
                after={
                  parked ? (
                    <>
                      {split && <SplitUnseen split={split} onDone={onAnswered} noPauseNote={Boolean(lookAgain)} />}
                      {lookAgain && (
                        <LookAgainDue lookAgain={lookAgain} splitKey={split?.key} onGiveUp={onGiveUp} onDone={onAnswered} />
                      )}
                    </>
                  ) : (
                    q.lookBack && <LookBackAfter question={q} onAnswered={onAnswered} />
                  )
                }
                onNotNow={onNotNow && !q.lookBack && !parked ? () => onNotNow(q) : undefined}
              />
            );
          })}
        </ul>
      )}

      {node.children.length > 0 && (
        <div className="hatch-ballot-nested">
          {node.children.map((child) => (
            <BallotBranch
              key={child.key}
              node={child}
              splits={splits}
              lookAgains={lookAgains}
              projects={projects}
              onAnswered={onAnswered}
              onPreview={onPreview}
              onNotNow={onNotNow}
              onGiveUp={onGiveUp}
            />
          ))}
        </div>
      )}
    </section>
  );
}

/** A look-back's decision, under its question: who answered and what was
    said, where a session did, else today's plain "Decided without you" -
    then Keep and Overturn. */
function LookBackAfter({ question, onAnswered }: { question: Question; onAnswered: () => void }) {
  const program = programAnswer(question.answers);
  const wentAheadOn = program?.first ?? question.settledOn ?? keepOption(question.options);

  return (
    <>
      <div className="hatch-ballot-card-decided">
        {program ? (
          <>
            <p>
              <strong>Answered by a session</strong>: {program.by}
            </p>
            <p>{wentAheadOn}</p>
            {program.rest && (
              <>
                <p>
                  <strong>Found in</strong>
                </p>
                <div className="hatch-markdown" dangerouslySetInnerHTML={{ __html: renderMarkdown(program.rest) }} />
              </>
            )}
          </>
        ) : (
          <p>
            <strong>Decided without you</strong>
            {wentAheadOn !== null && <>: {wentAheadOn}</>}
          </p>
        )}
        {settledWords(question) && <p className="text-muted">{settledWords(question)}</p>}
      </div>
      <LookBackPresses
        issueKey={question.issueKey}
        questionId={question.id}
        options={question.options}
        wentAheadOn={wentAheadOn}
        ambitionKey={question.ambitionKey}
        onDone={onAnswered}
      />
    </>
  );
}
