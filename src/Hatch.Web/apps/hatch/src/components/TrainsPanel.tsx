import { Link } from 'react-router-dom';
import { Badge } from '@hatch/ui';
import { moverChip, ordinal, questionMark, readAge } from '../lib/trains';
import type { IssueCard, TrainRow } from '../types';

/** The id a row's panel is drawn under - the `<li>` `TrainsModal` wraps it in - and the button that opens
    it points at with `aria-controls`. */
export function trainsPanelId(key: string): string {
  return `hatch-trains-why-${key}`;
}

/**
 * The panel a pressed row opens under it: why it stands where it does, what happens next, every question
 * the board asked in order, and the row's own events.
 *
 * A pure view of the row the read already gives. Nothing here works out an order, a sentence or an answer -
 * `lib/trains` supplies only the small turns of phrase (an ordinal, a question's mark) this draws them
 * with, the same way the rest of `TrainsModal.tsx` draws a line.
 */
export function TrainsPanel({
  row,
  now,
  card,
  onShow,
  onClose,
}: {
  row: TrainRow;
  /** The moment "how long ago" is read from. */
  now: Date;
  /** The board's own card for this row, or undefined where it holds none - "Show it on the board" is
      disabled then. */
  card: IssueCard | undefined;
  /** Closes the dialog and brings the card up on the board. */
  onShow: () => void;
  onClose: () => void;
}) {
  const why = row.why;
  if (!why) return null;
  const steps = row.steps ?? [];
  const questions = row.questions ?? [];
  const events = row.events ?? [];

  return (
    <div className="hatch-trains-why">
      <div className="hatch-trains-why-col">
        <section className="hatch-trains-why-section" aria-label="Why it is where it is">
          <h4 className="hatch-trains-why-heading">Why it is {ordinal(why.position)}</h4>
          {why.facts && (
            <div className="hatch-trains-why-facts">
              {why.facts.map((fact) => (
                <div key={fact.name} className="hatch-trains-why-fact">
                  <span className="hatch-trains-why-fact-name">{fact.name}</span>
                  <span className="hatch-trains-why-fact-says">{fact.says}</span>
                  <Badge tone="muted">{fact.effect}</Badge>
                </div>
              ))}
            </div>
          )}
          <p className="hatch-trains-why-sentence">{why.sentence}</p>
        </section>

        <section className="hatch-trains-why-section" aria-label="What happens next">
          <h4 className="hatch-trains-why-heading">What happens next</h4>
          <ol className="hatch-trains-why-steps">
            {steps.map((step, i) => {
              const mover = moverChip(step.actor);
              return (
                <li key={i} className="hatch-trains-why-step">
                  <span className="hatch-trains-why-step-n" aria-hidden="true">
                    {i + 1}
                  </span>
                  <span className="hatch-trains-why-step-body">
                    <span className="hatch-trains-mover-ring" aria-hidden="true">
                      {mover.letter}
                    </span>
                    <span className="hatch-trains-why-step-mover">{mover.words}</span>
                    <span className="hatch-trains-why-step-words">{step.words}</span>
                  </span>
                </li>
              );
            })}
          </ol>
        </section>

        <section className="hatch-trains-why-section" aria-label="On this ticket">
          <h4 className="hatch-trains-why-heading">On this ticket</h4>
          <ul className="hatch-trains-why-events">
            {events.map((event, i) => (
              <li key={i} className="hatch-trains-why-event">
                <span className="hatch-trains-why-event-age">{readAge(event.at, now)}</span>
                <span>{event.sentence}</span>
              </li>
            ))}
          </ul>
        </section>
      </div>

      <div className="hatch-trains-why-col">
        <section className="hatch-trains-why-section" aria-label="What the board checked, in order">
          <h4 className="hatch-trains-why-heading">What the board checked, in order</h4>
          <ol className="hatch-trains-why-questions">
            {questions.map((q) => {
              const mark = questionMark(q.status);
              const reached = q.status !== 'not-reached';
              return (
                <li key={q.id} className={`hatch-trains-q hatch-trains-q--${q.status}`}>
                  <span className="hatch-trains-q-mark" aria-hidden="true">
                    {mark.mark}
                  </span>
                  <span className="hatch-trains-vh">{mark.words}</span>
                  <div className="hatch-trains-q-body">
                    <div className="hatch-trains-q-ask">{q.ask}</div>
                    {reached && <div className="hatch-trains-q-answer">{q.answer}</div>}
                    {reached && q.facts && (
                      <div className="hatch-trains-q-facts">
                        {q.facts.commit && (
                          <span>
                            commit <code className="hatch-trains-sha">{q.facts.commit.slice(0, 7)}</code>
                          </span>
                        )}
                        {q.facts.branch && <span className="mono">{q.facts.branch}</span>}
                        {q.facts.runner && <span>{q.facts.runner}</span>}
                        {q.facts.at && <span>{readAge(q.facts.at, now)}</span>}
                        {q.facts.trunk && (
                          <span>
                            against {q.facts.trunk} at{' '}
                            <code className="hatch-trains-sha">{(q.facts.trunkCommit ?? '').slice(0, 7)}</code>
                          </span>
                        )}
                      </div>
                    )}
                    {reached && q.facts?.trunkMoved && (
                      <div className="hatch-trains-q-moved">{q.facts.trunk} has moved since</div>
                    )}
                  </div>
                </li>
              );
            })}
          </ol>
        </section>
      </div>

      <div className="hatch-trains-why-links">
        <Link className="hatch-trains-why-link" to={`/issues/${row.key}`} onClick={onClose}>
          Open {row.key}
        </Link>
        {row.pullRequestUrl && (
          <a className="hatch-trains-why-link" href={row.pullRequestUrl} target="_blank" rel="noreferrer">
            Its pull request
          </a>
        )}
        <button type="button" className="hatch-trains-why-link" disabled={!card} onClick={onShow}>
          Show it on the board
        </button>
        <span className="hatch-trains-why-foot">
          The sentences are the board&apos;s own, the same ones <code>hatch queue</code> prints.
        </span>
      </div>
    </div>
  );
}
