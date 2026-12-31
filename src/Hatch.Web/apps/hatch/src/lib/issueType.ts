import { ISSUE_TYPES } from '../types';
import type { IssueType } from '../types';

/** The tile's outline: a rounded square for a size of work, a disc for the five
    types that are not one. */
export type TypeOutline = 'rounded' | 'disc';

export type TypePicture = 'layers' | 'bookmark' | 'tick' | 'beetle' | 'sun' | 'bulb' | 'funnel' | 'ladder' | 'briefcase' | 'egg';

export interface IssueTypeRow {
  name: IssueType;
  /** What `TypeBadge` prints. */
  word: string;
  outline: TypeOutline;
  picture: TypePicture;
  /** The face class the control's pill and steps wear. */
  class: string;
  title: string;
}

/** One row per type, in `ISSUE_TYPES` order - the one place that says what a
    type looks like and what it means. */
const ROWS: Record<IssueType, Omit<IssueTypeRow, 'name'>> = {
  ambition: {
    word: 'ambition',
    outline: 'rounded',
    picture: 'egg',
    class: 'ambition',
    title: 'A large aim, broken out into epics.',
  },
  epic: {
    word: 'epic',
    outline: 'rounded',
    picture: 'layers',
    class: 'epic',
    title: 'A large body of work, broken out into stories.',
  },
  reflection: {
    word: 'reflection',
    outline: 'disc',
    picture: 'sun',
    class: 'reflection',
    title: 'A look back at what happened, to learn from it.',
  },
  brainstorm: {
    word: 'brainstorm',
    outline: 'disc',
    picture: 'bulb',
    class: 'brainstorm',
    title: 'A round of ideas for the project, filed as epics.',
  },
  screening: {
    word: 'screening',
    outline: 'disc',
    picture: 'funnel',
    class: 'screening',
    title: 'A read of the pitches sent in from outside, to see which are worth a look.',
  },
  shaping: {
    word: 'shaping',
    outline: 'disc',
    picture: 'ladder',
    class: 'shaping',
    title: "A draft of an area's next levels, for a person to read.",
  },
  work: {
    word: 'work',
    outline: 'rounded',
    picture: 'briefcase',
    class: 'work',
    title: 'A size of work that holds other work, to any depth, down to the stories, tasks and bugs.',
  },
  story: {
    word: 'story',
    outline: 'rounded',
    picture: 'bookmark',
    class: 'story',
    title: 'Something one person gets once it lands, broken out into tasks.',
  },
  task: {
    word: 'task',
    outline: 'rounded',
    picture: 'tick',
    class: 'task',
    title: 'One piece of work, small enough for one increment.',
  },
  bug: {
    word: 'bug',
    outline: 'disc',
    picture: 'beetle',
    class: 'bug',
    title: 'Something that is broken and should work.',
  },
};

export const ISSUE_TYPE_ROWS: IssueTypeRow[] = ISSUE_TYPES.map((name) => ({ name, ...ROWS[name] }));

export const issueTypeRow = (type: IssueType): IssueTypeRow => ISSUE_TYPE_ROWS.find((row) => row.name === type)!;
