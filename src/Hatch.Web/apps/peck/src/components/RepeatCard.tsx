/** What the card is told of the todo the line asks for again: its title, who first asked, and how many times it has been asked so far. */
export type RepeatMatch = { title: string; askedBy: string | null; times: number };

/** How many times a todo was asked before, in words: `once`, or `2 times`. */
const before = (times: number): string => (times === 1 ? 'once' : `${times} times`);

/**
 * The card above the capture bar when the line is already on the list: the
 * todo it matches, and the choice between counting the line as that ask again
 * and adding it as a new todo. Both buttons keep the input's focus, so the
 * keyboard stays up, as the `+` does.
 */
export function RepeatCard({ match, onCount, onAddNew }: { match: RepeatMatch; onCount: () => void; onAddNew: () => void }) {
  return (
    <section className="peck-repeat" aria-label="Already on your list">
      <p className="peck-repeat-label">Already on your list</p>
      <p className="peck-repeat-title">{`“${match.title}”`}</p>
      <p className="peck-repeat-asked">{match.askedBy ? `Asked by ${match.askedBy} · asked ${before(match.times)} before` : `Asked ${before(match.times)} before`}</p>
      <p className="peck-repeat-question">Is this the same ask?</p>
      <div className="peck-repeat-actions">
        <button type="button" className="peck-button peck-repeat-button" onPointerDown={(event) => event.preventDefault()} onClick={onCount}>
          Count it
        </button>
        <button type="button" className="peck-button peck-button--quiet peck-repeat-button" onPointerDown={(event) => event.preventDefault()} onClick={onAddNew}>
          Add as new
        </button>
      </div>
    </section>
  );
}
