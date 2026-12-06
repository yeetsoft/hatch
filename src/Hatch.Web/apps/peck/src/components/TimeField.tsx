import type { ShownTodo } from '../keep';
import { timeOf } from '../lib/timeShares';
import { timeWords } from '../lib/timeWords';

/**
 * The time counted on a todo, in all. Where more than one person has time it
 * opens, shut at first, to each person's share. Nothing at all where there is
 * none. Read from the phone's copy, so it shows with no signal.
 */
export function TimeField({ todo, ownerName }: { todo: Pick<ShownTodo, 'countedSeconds' | 'countedByPerson'>; ownerName?: string }) {
  const { total, people } = timeOf(todo, ownerName);
  if (total <= 0) return null;

  if (people.length < 2) {
    return <p className="peck-count peck-todo-time">{timeWords(total)}</p>;
  }

  return (
    <details className="peck-todo-time-shares">
      <summary className="peck-count">{timeWords(total)}</summary>
      <ul>
        {people.map((person) => (
          <li key={person.personId}>
            <span>{person.label}</span>
            <span className="peck-count">{timeWords(person.seconds)}</span>
          </li>
        ))}
      </ul>
    </details>
  );
}
