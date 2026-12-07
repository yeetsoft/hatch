import type { ClashField } from '../keep/changes';

/** What two people both did to a field, for the line over a clash. */
export const CLASH_VERBS: Record<ClashField, string> = {
  title: 'renamed',
  description: 'edited the notes',
  specification: 'edited the specification',
  dueAt: 'changed the due date',
  askedBy: 'changed who asked',
  source: 'changed where it came from',
  leftOutOfReport: "changed whether the client's report names it",
  state: 'changed its state',
  assignee: 'changed who has it',
};

/** A field by name, for a line that is not about a clash. */
export const FIELD_NAMES: Record<ClashField, string> = {
  title: 'the title',
  description: 'the notes',
  specification: 'the specification',
  dueAt: 'the due date',
  askedBy: 'who asked',
  source: 'where it came from',
  leftOutOfReport: "its place in the client's report",
  state: 'its state',
  assignee: 'who has it',
};

/** "You and Theo both renamed". `byName` is null where Hatch did not say who. */
export function clashHeading(field: ClashField, byName: string | null): string {
  return `You and ${byName ?? 'someone'} both ${CLASH_VERBS[field]}`;
}
