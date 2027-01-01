import { useState } from 'react';
import { Link } from 'react-router-dom';
import { Button } from '@hatch/ui';
import { addComment, setQuestionLevel, stopQuestionClock } from '../api/client';
import { LookBackPresses } from './LookBackPresses';
import { PictureRow } from './PictureRow';
import { NotNow, QuestionLevelControl, QuestionOptions } from './OpenQuestions';
import { LookAgainDue } from './LookAgainDue';
import { SplitUnseen } from './SplitUnseen';
import { questionEmptyWords } from '../lib/attention';
import { cardQueue, holdsWords, optionsRecommendedFirst, otherOptions, outcomeWords, programAnswer, rootOf, settledWords, shownCard, settleWords, thenWords } from '../lib/ballotCards';
import { message } from '../lib/errors';
import { renderMarkdown } from '../lib/markdown';
import { canRaise, fromQuestion, LEVEL_WORDS } from '../lib/questions';
import { picturesOffOptions } from '../lib/ticketPictures';
import type { BallotNode, BallotQuestion, Question, QuestionLevel } from '../types';

/**
 * The ballot one question at a time: the one holding the most work first.
 *
 * Skip is page state only. A skipped question goes to the back of the queue and
 * comes round again after the last; nothing is written, so a reload starts the
 * queue over in the server's order.
 *
 * A card is held from an answer that leaves something to read until Next, since
 * the page reads again on its own and the server no longer lists the question.
 */
export function BallotCards({
  questions,
  roots,
  onAnswered,
  onClose,
  onList,
  onNotNow,
  onGiveUp,
}: {
  questions: BallotQuestion[];
  roots: BallotNode[];
  /** An answer or a level landed: the page reads again, and the card moves on. */
  onAnswered: () => void;
  onClose: () => void;
  /** The switch to the list by issue. */
  onList: () => void;
  /** **Not now** was pressed beside the card's question. */
  onNotNow?: (question: Question) => void;
  /** **Give up** was pressed on a parked card, for the ticket with the day. */
  onGiveUp?: (key: string) => void;
}) {
  const [skipped, setSkipped] = useState<number[]>([]);
  const [held, setHeld] = useState<{ item: BallotQuestion; root: BallotNode | null; position: string } | null>(null);
  const queue = cardQueue(questions, skipped);
  const current = shownCard(queue, held?.item ?? null);

  if (current === null) {
    return (
      <div className="hatch-ballot-card hatch-ballot-clear">
        <p className="hatch-attention-empty">{questionEmptyWords()}</p>
        <Button onClick={onList}>Show the list by issue</Button>
      </div>
    );
  }

  const id = current.question.id;
  const rest = queue.filter((q) => q.question.id !== id);
  const index = questions.findIndex((q) => q.question.id === id);
  // Neither is known any more for a held card the server has stopped listing.
  const root = rootOf(roots, current.question.issueKey) ?? held?.root ?? null;
  const position = index < 0 && held ? held.position : `${index + 1} of ${questions.length}, most blocking first`;

  return (
    <BallotCard
      key={id}
      item={current}
      root={root}
      position={position}
      open={rest.filter((q) => !drawnAsLookBack(q)).length}
      lookBack={rest.filter(drawnAsLookBack).length}
      canSkip={rest.length > 0}
      onSkip={() => {
        setHeld(null);
        setSkipped([...skipped.filter((i) => i !== id), id]);
      }}
      onHold={() => setHeld({ item: current, root, position })}
      onAnswered={() => {
        setHeld(null);
        onAnswered();
      }}
      onClose={onClose}
      onNotNow={onNotNow}
      onGiveUp={onGiveUp}
    />
  );
}

/** Whether a card is for parked work: a split nobody has seen, or a day to look again that has come. */
const isParkedCard = (item: BallotQuestion): boolean => Boolean(item.split || item.lookAgain);

/** Whether a card is drawn as a look back. One for parked work is to answer,
    whether or not a session answered its question first. */
const drawnAsLookBack = (item: BallotQuestion): boolean => item.question.lookBack && !isParkedCard(item);

function BallotCard({
  item,
  root,
  position,
  open,
  lookBack,
  canSkip,
  onSkip,
  onHold,
  onAnswered,
  onClose,
  onNotNow,
  onGiveUp,
}: {
  item: BallotQuestion;
  root: BallotNode | null;
  position: string;
  open: number;
  lookBack: number;
  canSkip: boolean;
  onSkip: () => void;
  /** An answer is on its way that leaves something to read: keep this card until Next. */
  onHold: () => void;
  onAnswered: () => void;
  onClose: () => void;
  onNotNow?: (question: Question) => void;
  onGiveUp?: (key: string) => void;
}) {
  const { question, split, lookAgain } = item;
  const parked = isParkedCard(item);
  const decided = drawnAsLookBack(item);
  const asked = fromQuestion(question);
  const program = programAnswer(question.answers);
  const [body, setBody] = useState('');
  const [other, setOther] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [leveling, setLeveling] = useState(false);
  const [levelError, setLevelError] = useState<string | null>(null);
  const [stopping, setStopping] = useState(false);
  const [stopError, setStopError] = useState<string | null>(null);
  const [overturnOpen, setOverturnOpen] = useState(false);

  async function send(text: string) {
    setSaving(true);
    setError(null);
    try {
      await addComment(question.issueKey, { body: text, kind: 'answer', answersId: question.id });
      onAnswered();
    } catch (err) {
      setError(message(err));
    } finally {
      setSaving(false);
    }
  }

  async function pickLevel(level: QuestionLevel) {
    setLeveling(true);
    setLevelError(null);
    try {
      await setQuestionLevel(question.issueKey, question.id, level);
      onAnswered();
    } catch (err) {
      setLevelError(message(err));
    } finally {
      setLeveling(false);
    }
  }

  async function stopClock() {
    setStopping(true);
    setStopError(null);
    try {
      await stopQuestionClock(question.issueKey, question.id);
      onAnswered();
    } catch (err) {
      setStopError(message(err));
    } finally {
      setStopping(false);
    }
  }

  // The options the card draws, whose pictures the row then leaves out. A look
  // back draws none until Overturn is pressed.
  const optionsDrawn = !decided
    ? question.options
    : overturnOpen
      ? otherOptions(question.options, item.wentAheadOn)
      : null;
  const settle = decided || parked ? '' : settleWords(question, new Date());
  const settledLine = decided ? settledWords(question) : '';

  return (
    <section className="hatch-ballot-card" aria-label="Question">
      <header className="hatch-ballot-card-bar">
        <strong>Ballot</strong>
        <span className="text-muted hatch-ballot-card-position">{position}</span>
        <Button onClick={onClose}>
          Close
        </Button>
      </header>

      <div className="hatch-ballot-card-chain">
        {root && root.key !== question.issueKey && <span className="hatch-ballot-card-root">{root.title}</span>}
        <Link to={`/issues/${question.issueKey}`} className="hatch-ballot-card-issue">
          <span className="hatch-ballot-key">{question.issueKey}</span> {question.issueTitle}
        </Link>
      </div>

      <div
        className="hatch-markdown hatch-question-body"
        dangerouslySetInnerHTML={{ __html: renderMarkdown(question.body) }}
      />

      <PictureRow pictures={picturesOffOptions(item.pictures, optionsDrawn)} />

      {parked ? (
        <>
          {split && <SplitUnseen split={split} onDone={onAnswered} noPauseNote={Boolean(lookAgain)} />}
          {lookAgain && (
            <LookAgainDue lookAgain={lookAgain} splitKey={split?.key} onGiveUp={onGiveUp} onDone={onAnswered} />
          )}
        </>
      ) : (
        <div className="hatch-ballot-card-pills">
          <span className="hatch-ballot-card-pill">{holdsWords(item.holds)}</span>
          <span className="hatch-ballot-card-pill">{LEVEL_WORDS[question.level]}</span>
        </div>
      )}

      {settle && <p className="hatch-ballot-card-settle">{settle}</p>}

      {decided ? (
        <>
          <div className="hatch-ballot-card-decided">
            {program ? (
              <>
                <p>
                  <strong>Answered by a session</strong>: {program.by}
                </p>
                <p>{item.wentAheadOn}</p>
                {program.rest && (
                  <>
                    <p>
                      <strong>Found in</strong>
                    </p>
                    <div
                      className="hatch-markdown"
                      dangerouslySetInnerHTML={{ __html: renderMarkdown(program.rest) }}
                    />
                  </>
                )}
              </>
            ) : (
              <p>
                <strong>Decided without you</strong>
                {item.wentAheadOn !== null && <>: {item.wentAheadOn}</>}
              </p>
            )}
            {settledLine && <p className="text-muted">{settledLine}</p>}
            <p className="text-muted">{outcomeWords(item)}</p>
          </div>
          <LookBackPresses
            issueKey={question.issueKey}
            questionId={question.id}
            options={question.options}
            wentAheadOn={item.wentAheadOn}
            ambitionKey={question.ambitionKey}
            onHold={onHold}
            onDone={onAnswered}
            onOpenOverturn={() => setOverturnOpen(true)}
          />
        </>
      ) : (
        <>
          {question.options && (
            <QuestionOptions
              options={optionsRecommendedFirst(question.options)}
              onChoose={(option) => {
                if (!saving) void send(option.label);
              }}
            />
          )}

          {/* A parked card's question is already set aside. */}
          {onNotNow && !parked && <NotNow onPress={() => onNotNow(question)} />}

          {other ? (
            <div className="hatch-answer-box">
              <input
                type="text"
                value={body}
                aria-label="Your answer"
                placeholder="The decision, in a sentence."
                onChange={(e) => setBody(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === 'Enter' && !e.nativeEvent.isComposing && body.trim() && !saving) void send(body);
                }}
              />
              <Button variant="primary" loading={saving} disabled={!body.trim()} onClick={() => void send(body)}>
                Answer
              </Button>
            </div>
          ) : (
            <Button className="hatch-ballot-card-other" onClick={() => setOther(true)}>
              Say something else
            </Button>
          )}
          {error && <p className="text-danger">{error}</p>}

          {!parked && question.settle?.at && (
            <Button className="hatch-ballot-card-stop" loading={stopping} onClick={() => void stopClock()}>
              Stop the clock
            </Button>
          )}
          {stopError && <p className="text-danger">{stopError}</p>}

          {!parked && (
            <QuestionLevelControl
              level={question.level}
              canRaise={canRaise(asked)}
              busy={leveling}
              error={levelError}
              onPick={(level) => void pickLevel(level)}
            />
          )}
        </>
      )}

      <footer className="hatch-ballot-card-foot">
        <span className="text-muted">{thenWords(open, lookBack)}</span>
        <Button disabled={!canSkip} onClick={onSkip}>
          Skip
        </Button>
      </footer>
    </section>
  );
}
