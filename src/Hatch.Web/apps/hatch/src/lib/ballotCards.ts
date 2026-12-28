/* The ballot drawn one card at a time: which question is on the card, and the
   sentences around it. Pure, so the order and the words can be read without a
   page to render. */

import type { BallotNode, BallotQuestion, Comment, Question, QuestionOption } from '../types';

/** The root holding `issueKey` at any depth, or null where no root does. */
export function rootOf(roots: BallotNode[], issueKey: string): BallotNode | null {
  const holds = (node: BallotNode): boolean => node.key === issueKey || node.children.some(holds);
  return roots.find(holds) ?? null;
}

/**
 * The questions in the order the cards come: those not skipped, in the order
 * the server ranked them, then those skipped, in the order they were skipped.
 * A skipped id the server no longer lists - answered elsewhere - is dropped.
 */
export function cardQueue(questions: BallotQuestion[], skipped: number[]): BallotQuestion[] {
  const byId = new Map(questions.map((q) => [q.question.id, q]));
  const later = skipped.flatMap((id) => byId.get(id) ?? []);
  const skippedIds = new Set(skipped);
  return [...questions.filter((q) => !skippedIds.has(q.question.id)), ...later];
}

/**
 * The card on screen: the first of the queue, unless one is held. An answer that
 * leaves something to read - the task an overturn filed - holds its card until
 * the person presses Next, and by then the server may no longer list it. A held
 * card the server still lists is drawn from what the server says now.
 */
export function shownCard(queue: BallotQuestion[], held: BallotQuestion | null): BallotQuestion | null {
  if (held === null) return queue[0] ?? null;
  return queue.find((q) => q.question.id === held.question.id) ?? held;
}

/** The options with the recommended one first and the rest as they were. */
export const optionsRecommendedFirst = (options: QuestionOption[]): QuestionOption[] => [
  ...options.filter((o) => o.recommended),
  ...options.filter((o) => !o.recommended),
];

/** What overturning can say instead: every option but the one the work went ahead on. */
export const otherOptions = (options: QuestionOption[] | null, wentAheadOn: string | null): QuestionOption[] =>
  (options ?? []).filter((o) => o.label !== wentAheadOn);

/** What answering the question lets go of, as the pill says it. */
export const holdsWords = (holds: number): string =>
  holds === 0 ? 'Holds nothing' : `Holds ${holds} ${holds === 1 ? 'issue' : 'issues'}`;

/** The card's footer: what is behind this question. A look-back question is one
    already decided without the person, so it is counted apart. */
export function thenWords(open: number, lookBack: number): string {
  const clauses = [
    open > 0 ? `${open} more to answer` : null,
    lookBack > 0 ? `${lookBack} decided without you to look over` : null,
  ].filter((c): c is string => c !== null);
  return clauses.length === 0 ? 'Nothing else is waiting' : `Then ${clauses.join(', and ')}`;
}

/** The recommended option's label - what a look-back question's work went ahead
    on - or null where the question recommended none. */
export const keepOption = (options: QuestionOption[] | null): string | null =>
  options?.find((o) => o.recommended)?.label ?? null;

/** The first answer a key wrote, split at its first non-blank line - who
    wrote it, that line, and everything after, trimmed - or null where no key
    has answered. What a look-back draws instead of "Decided without you". */
export function programAnswer(answers: Comment[]): { by: string; first: string; rest: string } | null {
  const answer = answers.find((a) => a.authorKind === 'key');
  if (!answer) return null;

  const lines = answer.body.replace(/\r\n/g, '\n').split('\n');
  const at = lines.findIndex((l) => l.trim().length > 0);
  if (at === -1) return { by: answer.author, first: '', rest: '' };

  return { by: answer.author, first: lines[at].trim(), rest: lines.slice(at + 1).join('\n').trim() };
}

/** What has happened to the issue since the decision, as one sentence: the
    column it stands in, when it closed, and how its work reached the trunk.
    Each clause is left out where the route carries nothing for it. */
export function outcomeWords(item: BallotQuestion): string {
  const clauses = [
    item.issueStatus ? `it stands in ${item.issueStatus}` : null,
    item.closedAt ? `closed ${new Date(item.closedAt).toLocaleDateString()}` : null,
    item.merged === true
      ? 'its pull request merged'
      : item.landings && item.landings.length > 0
        ? 'its work landed on the trunk'
        : null,
  ].filter((c): c is string => c !== null);
  if (clauses.length === 0) return '';
  const sentence = clauses.join(', ');
  return `${sentence[0].toUpperCase()}${sentence.slice(1)}.`;
}

/** A time of day in the reader's own zone and locale. */
export const timeOfDay = (at: string | Date): string =>
  new Date(at).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });

/** How far off a time is, in words: "any moment now" under a minute or past
    due, then minutes, hours, and from two days on, days. */
export function relativeWords(at: string | Date, now: Date): string {
  const ms = new Date(at).getTime() - now.getTime();
  if (ms < 60_000) return 'any moment now';

  const minutes = Math.round(ms / 60_000);
  if (minutes < 60) return `in ${minutes} ${minutes === 1 ? 'minute' : 'minutes'}`;

  if (ms >= 48 * 3_600_000) return `in ${Math.round(ms / 86_400_000)} days`;
  const hours = Math.round(ms / 3_600_000);
  return `in ${hours} ${hours === 1 ? 'hour' : 'hours'}`;
}

const undoWords = (undo: Question['undo']): string | null =>
  undo === 'easy' ? 'Easy to undo.' : undo === 'hard' ? 'Hard to undo.' : null;

/** What an open question's clock says: when it settles and on what, or why it
    never does. '' where the read carries no forecast. */
export function settleWords(question: Question, now: Date): string {
  const settle = question.settle;
  if (!settle) return '';
  if (settle.why === 'stopped') return 'The clock is stopped. It waits for you.';
  if (settle.why) return settle.whyText ?? '';
  if (!settle.at) return '';

  const since = settle.needsPerson ? ', since the recommendation needs a person' : '';

  return [
    `Goes ahead on "${settle.option}" at ${timeOfDay(settle.at)}, ${relativeWords(settle.at, now)}${since}.`,
    undoWords(question.undo),
  ]
    .filter((c): c is string => c !== null)
    .join(' ');
}

/** The wait the board sat through, as "1-hour" where it is whole hours and
    "45-minute" where it is not. */
const waitWords = (minutes: number): string =>
  minutes % 60 === 0 ? `${minutes / 60}-hour` : `${minutes}-minute`;

/** What a settled question says: what the board went ahead on, when, after
    which wait, at which level. '' where the question never settled. The wait
    clause is left out where it was not recorded. */
export function settledWords(question: Question): string {
  if (!question.settledAt) return '';

  const grade = question.undo ? ` for ${question.undo} questions` : '';
  const wait = question.settle?.waitMinutes != null ? `, after the ${waitWords(question.settle.waitMinutes)} wait${grade}` : '';
  const on = question.settledOn ? ` on "${question.settledOn}"` : '';
  return `The board went ahead${on} at ${timeOfDay(question.settledAt)}${wait}, at ${question.level}.`;
}
