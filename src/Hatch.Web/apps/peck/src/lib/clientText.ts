/**
 * The client's version as plain text, for pasting into an email or a message: line breaks and hyphens, and nothing
 * else. It is made from `clientReport`'s answer alone, so what is copied is what is on the screen, with the hours
 * only where the tick lets them stand and no todo that was left out. Every todo is a line: a fold is for a screen.
 */
import type { ClientReport } from './clientReport';

/** One line: whitespace and line breaks in a title fold to single spaces, so one todo is one line. */
const oneLine = (text: string): string => text.replace(/\s+/g, ' ').trim();

export function clientText({ listName, title, answer }: { listName: string; title: string; answer: ClientReport }): string {
  const blocks: string[] = [[`${oneLine(listName)} · ${oneLine(title)}`, ...answer.sentences.map(oneLine)].join('\n')];

  if (answer.delivered.length > 0) {
    // "Delivered" stands directly over the first group's heading; a blank line comes between the groups.
    answer.delivered.forEach((group, index) => {
      const lines = [oneLine(group.heading), ...group.todos.map((todo) => `- ${oneLine(todo.title)}`)];
      blocks.push((index === 0 ? ['Delivered', ...lines] : lines).join('\n'));
    });
  }

  const { shipped } = answer;
  if (shipped) {
    const lines = shipped.line !== null ? [shipped.line] : shipped.named.map((ticket) => `- ${oneLine(`${ticket.key} ${ticket.title}`)}`);
    if (shipped.line === null && shipped.more > 0) lines.push(`and ${shipped.more} more`);
    blocks.push(['Shipped by engineering', ...lines].join('\n'));
  }

  return blocks.join('\n\n');
}
