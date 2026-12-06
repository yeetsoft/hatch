import type { Aside, ClashField } from '../keep/changes';
import { questionsFrom, type Question } from './clashQuestions';

/**
 * The clash questions that are about one field of one todo. `names` are what the
 * todo goes by: its key, and for one made on this phone the id of its `make`,
 * since a change made before the key arrived names the id. A refusal is the
 * strip's to tell, so it is never one of these.
 */
export function narrowTo(questions: readonly Question[], names: readonly string[], field?: ClashField): Extract<Question, { kind: 'clash' }>[] {
  return questions.filter(
    (question): question is Extract<Question, { kind: 'clash' }> =>
      question.kind === 'clash' && question.todoKey !== null && names.includes(question.todoKey) && (field === undefined || question.field === field),
  );
}

/** The fields of one todo that have a clash waiting for the person. */
export function fieldsNeedingYou(aside: readonly Aside[], names: readonly string[]): Set<ClashField> {
  return new Set(narrowTo(questionsFrom(aside, new Map()), names).map((question) => question.field));
}
