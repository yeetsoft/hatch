/* What was said on the demo's tickets: comments, and the questions asked of a
   person. Written the way a runner and a person would write them, in the house
   voice - the outcome first, then the sha and branch, in short sentences.

   A question appears twice, as a `Question` and as a `kind: 'question'` comment
   with the same id, so the ticket page and the questions page agree. */

import type { Comment, Issue, Question, QuestionOption } from '../../types';
import { people } from './people';
import { ago, offsetMs } from './time';

interface Note {
  key: string;
  by: string;
  at: string;
  body: string;
}

const note = (key: string, by: string, at: string, body: string): Note => ({ key, by, at, body });

const PEOPLE = new Set(people.map((person) => person.name));

function comment(id: number, by: string, at: string, body: string, rest: Partial<Comment> = {}): Comment {
  return {
    id,
    author: by,
    body,
    kind: '',
    answersId: null,
    options: null,
    createdAt: at,
    deliveredAt: null,
    deliveredTo: null,
    level: null,
    answeredAfter: false,
    authorKind: PEOPLE.has(by) ? 'person' : 'key',
    ...rest,
  };
}

/** Plain notes, in any order: the builder sorts them and numbers them. */
export const notes: Note[] = [
  note('CAFE-1', 'Ada Quasar', ago('44d'), 'Opening this ambition. The principles in the Specification are the ones I will hold every epic to.'),
  note('CAFE-1', 'Pipette', ago('2h'), 'Checked the capabilities against the trunk. Two hold, one does not and one cannot be told yet. Paying in one step does not hold.'),
  note('CAFE-2', 'Ada Quasar', ago('39d'), 'The order of the stories matters here: scanning first, then the menu, then paying.'),
  note('CAFE-2', 'Pipette', ago('25m'), 'Two of the four stories have landed or are close. The menu is in review and paying waits on it.'),
  note('CAFE-3', 'Bo Perigee', ago('22d'), 'Done. Scanning a code now opens the menu with the table named at the top. Pull request 12.'),
  note('CAFE-3', 'Ada Quasar', ago('21d'), 'Merged. Thank you.'),
  note('CAFE-4', 'Pipette', ago('24d'), 'Each table now has a code made from its number. Branch cafe-4-table-codes, sha 3fa9b21.'),
  note('CAFE-5', 'Pipette', ago('21d'), 'The browser reads a code from the camera, or from a number typed by hand. Branch cafe-5-read-a-code, sha 91c7d0e.'),
  note('CAFE-6', 'Cass Nebula', ago('50m'), 'The menu works end to end. The allergen task is the last open piece, and it is under way.'),
  note('CAFE-6', 'Ada Quasar', ago('20m'), 'Reading the pull request now.'),
  note('CAFE-7', 'Pipette', ago('1d'), 'The menu list is up for review. Branch cafe-7-menu-list, sha 5d2e8a0, pull request 29.'),
  note('CAFE-8', 'Nimbus', ago('25m'), 'Started. Reading the menu component before adding the allergen row.'),
  note('CAFE-8', 'Cass Nebula', ago('3h'), 'Ask the kitchen first which drinks contain nuts. That to-do is on the opening list.'),
  note('CAFE-9', 'Bo Perigee', ago('3h'), 'Needs a decision on running out of credit before anyone builds the hold. Asked on the ticket.'),
  note('CAFE-10', 'Pipette', ago('3h'), 'Filed from the payment story. The hold keeps the credit until the drink is handed over.'),
  note('CAFE-11', 'Cass Nebula', ago('6h'), 'Reproduced. Three drinks at 3.45 show 10.34, because each line is rounded down before they are added.'),
  note('CAFE-11', 'Pipette', ago('5h'), 'The plan is to add up in whole cents and round once. Ada has marked it expedited.'),
  note('CAFE-12', 'Dev Apogee', ago('27d'), 'Owning this one. The screen is a plain list in large type, readable from a metre away.'),
  note('CAFE-13', 'Pipette', ago('40m'), 'One task is done and one has stalled. See the live list task for why.'),
  note('CAFE-14', 'Pipette', ago('15d'), 'The endpoint serves open orders, oldest first. Branch cafe-14-order-queue, sha c80d4e7, pull request 18.'),
  note('CAFE-15', 'Sprocket', ago('40m'), 'Nothing was pushed this session. The list test needs a fixture for an empty queue and I could not find one. The ticket is where I found it.'),
  note('CAFE-15', 'Dev Apogee', ago('20m'), 'I will add a fixture for the empty queue. The board can resume this one after that.'),
  note('CAFE-16', 'Dev Apogee', ago('4d'), 'Waits on the live list. The chime is a separate task.'),
  note('CAFE-17', 'Pipette', ago('4d'), 'Waits on the live list task. There is nothing to build until it lands.'),
  note('CAFE-18', 'Cass Nebula', ago('5d'), 'Not ready until the menu data carries a day-cycle field. Dated for next week.'),
  note('CAFE-19', 'Cass Nebula', ago('5d'), 'A rough idea only. It needs breaking down before anyone can build it.'),
  note('CAFE-20', 'Ada Quasar', ago('1h'), 'Moved to breakdown. I want the runbook and the reflection filed under it.'),
  note('CAFE-21', 'Pipette', ago('3d'), 'Drafted from the month\'s work log. It covers what shipped, what stalled and what it cost.'),
  note('CAFE-22', 'Cass Nebula', ago('2d'), 'Ten stamps to a free drink felt right in the café. Open to other numbers.'),
  note('CAFE-24', 'Pipette', ago('1d'), 'Waits on earning stamps. Redeeming has nothing to redeem until then.'),
  note('CAFE-25', 'Ada Quasar', ago('10d'), 'Both stories are done. Closing the epic.'),
  note('CAFE-26', 'Dev Apogee', ago('16d'), 'Text size now follows the tablet\'s own setting. Pull request 21 merged.'),
  note('CAFE-27', 'Pipette', ago('17d'), 'Price contrast is raised to the accessible ratio. Branch cafe-27-price-contrast, sha 2b7f6c1.'),
  note('CAFE-28', 'Bo Perigee', ago('10d'), 'Every control on the order page now has a name a screen reader says aloud. Pull request 24 merged.'),
  note('CAFE-29', 'Cass Nebula', ago('1d'), 'Seen on third-deck tablets only. A picture reloads when the page wakes from sleep.'),
  note('CAFE-30', 'Dev Apogee', ago('2d'), 'Measured it: the lower decks wait seven seconds on menu pictures. Smaller pictures would help.'),
  note('CAFE-30', 'Ada Quasar', ago('1d'), 'Due in three days, when the lower decks open a second café.'),
  note('CAFE-31', 'Bo Perigee', ago('14d'), 'Fixed. Reorder now keeps the cup size. Pull request 19 merged.'),
  note('CAFE-32', 'Pipette', ago('11d'), 'Nothing urgent. Five packages are behind, one by a major version.'),
  note('CAFE-33', 'Bo Perigee', ago('2d'), 'Started a list of the usual stuck orders. A barista needs to check it.'),
  note('CAFE-34', 'Pipette', ago('1d'), 'Flagged dangerous because the test floods the queue. A runner that refuses dangerous work will skip it.'),
  note('CAFE-35', 'Pipette', ago('19d'), 'The build scripts are down from nine files to four. Branch cafe-35-tidy-build-scripts, sha 6a1d9f3.'),
  note('CAFE-36', 'Ada Quasar', ago('20d'), 'Staging is now called dock. Pull request 16 merged.'),
  note('CAFE-37', 'Cass Nebula', ago('26d'), 'Added a cup icon. Pull request 9 merged.'),
  note('CAFE-38', 'Dev Apogee', ago('6d'), 'Left for later. It needs the ready button first.'),
  note('CAFE-39', 'Pipette', ago('2d'), 'Spotted while reading the screen code. The menu is fetched on every refresh.'),
  note('CAFE-40', 'Pipette', ago('12d'), 'Orders over four minutes are now logged with their table. Branch cafe-40-log-slow-orders, sha 0e4c7ab, pull request 20.'),
];

interface QuestionSeed {
  id: number;
  key: string;
  by: string;
  at: string;
  body: string;
  options: QuestionOption[] | null;
  level: Question['level'];
  /** Why it is a person's; left out where the asker gave none. */
  reason?: Question['reason'];
  answer: { by: string; at: string; body: string } | null;
  /** When the board settled it after it waited too long. */
  settledAt?: string;
  /** When a person overturned it; the answer is what they decided instead. */
  overturnedAt?: string;
}

const questionSeeds: QuestionSeed[] = [
  {
    id: 1001,
    key: 'CAFE-9',
    by: 'Pipette',
    at: ago('3h'),
    body: 'Should a person be able to order when their credit will not cover it?',
    level: 'hold',
    reason: 'money',
    options: [
      {
        label: 'Refuse the order',
        detail: 'The person is asked to top up first. Simple, and nothing is ever owed. Costs a step for someone who is a few cents short.',
        recommended: true,
      },
      {
        label: 'Allow a small overdraft',
        detail: 'The order goes through and the balance goes below zero, up to a limit. Friendlier, but the café carries the risk and the finance office must agree a limit.',
        recommended: false,
      },
    ],
    answer: null,
  },
  {
    id: 1002,
    key: 'CAFE-6',
    by: 'Cass Nebula',
    at: ago('12d'),
    body: 'Should the menu show prices with the station tax included?',
    level: 'build',
    reason: 'user-sees',
    options: [
      { label: 'Show the full price', detail: 'One number per drink. It matches what the person pays.', recommended: true },
      { label: 'Show price and tax apart', detail: 'Two numbers per drink. More exact, but harder to read on a small tablet.', recommended: false },
    ],
    answer: { by: 'Bo Perigee', at: ago('11d'), body: 'Show the full price' },
  },
  {
    id: 1003,
    key: 'CAFE-16',
    by: 'Dev Apogee',
    at: ago('4d'),
    body: 'Does the ready message need a sound, or is the screen enough?',
    level: 'build',
    options: null,
    answer: null,
  },
  {
    id: 1004,
    key: 'CAFE-7',
    by: 'Pipette',
    at: ago('5d'),
    body: 'Should a drink that has run out stay on the menu list?',
    level: 'build',
    reason: 'user-sees',
    options: [
      { label: 'Show it as sold out', detail: 'The person sees it is missing today and does not look for it.', recommended: true },
      { label: 'Hide it', detail: 'A shorter list, but a regular may think the drink is gone for good.', recommended: false },
    ],
    settledAt: ago('4d'),
    answer: { by: 'Cass Nebula', at: ago('2d'), body: 'Show it as sold out' },
  },
  {
    id: 1005,
    key: 'CAFE-14',
    by: 'Pipette',
    at: ago('6d'),
    body: 'Should the order queue drop an order as soon as it is ready?',
    level: 'build',
    reason: 'hard-to-undo',
    options: [
      { label: 'Drop it at once', detail: 'The screen only shows what is left to make.', recommended: true },
      { label: 'Keep it until collected', detail: 'The barista can see what is still on the counter. The list grows longer.', recommended: false },
    ],
    settledAt: ago('5d'),
    overturnedAt: ago('3d'),
    answer: { by: 'Dev Apogee', at: ago('3d'), body: 'Keep it until collected' },
  },
  {
    id: 1006,
    key: 'CAFE-32',
    by: 'Pipette',
    at: ago('3d'),
    body: 'Should the update wait for a major release of the payments library?',
    level: 'build',
    reason: 'hard-to-undo',
    options: [
      { label: 'Wait for the release', detail: 'Nothing breaks, but the rest stays out of date a while longer.', recommended: true },
      { label: 'Update now', detail: 'Everything is current at once, and the payments code is rewritten for the new version.', recommended: false },
    ],
    answer: null,
  },
];

const ANSWER_OFFSET = 1000;

/** Every comment by issue key, oldest first: the notes, then each question and
    its answer where it has one. */
export function buildComments(): Record<string, Comment[]> {
  const out: Record<string, Comment[]> = {};
  const sorted = [...notes].sort((a, b) => offsetMs(a.at) - offsetMs(b.at));
  sorted.forEach((n, index) => {
    (out[n.key] ??= []).push(comment(index + 1, n.by, n.at, n.body));
  });
  for (const q of questionSeeds) {
    const list = (out[q.key] ??= []);
    list.push(comment(q.id, q.by, q.at, q.body, { kind: 'question', options: q.options, level: q.level }));
    if (q.answer !== null) {
      list.push(comment(q.id + ANSWER_OFFSET, q.answer.by, q.answer.at, q.answer.body, { kind: 'answer', answersId: q.id }));
    }
    list.sort((a, b) => offsetMs(a.createdAt) - offsetMs(b.createdAt));
  }
  return out;
}

/** The questions, each with the comment that answers it. Empty `answers` is
    what "open" means. */
export function buildQuestions(issues: Issue[], comments: Record<string, Comment[]>): Question[] {
  const titles = new Map(issues.map((issue) => [issue.key, issue.title]));
  return questionSeeds.map((q) => {
    const answers = (comments[q.key] ?? []).filter((c) => c.answersId === q.id);
    return {
      id: q.id,
      issueKey: q.key,
      issueTitle: titles.get(q.key) ?? '',
      body: q.body,
      askedBy: q.by,
      askedAt: q.at,
      options: q.options,
      answers,
      level: q.level,
      reason: q.reason ?? null,
      lookBack: false,
      ambitionKey: 'CAFE-1',
      settledAt: q.settledAt ?? null,
      overturnedAt: q.overturnedAt ?? null,
    };
  });
}

/** Who said each thing, for the events that go with it. */
export function commentEvents(): { key: string; by: string; at: string; kind: 'commented' | 'asked' | 'answered' }[] {
  return [
    ...notes.map((n) => ({ key: n.key, by: n.by, at: n.at, kind: 'commented' as const })),
    ...questionSeeds.map((q) => ({ key: q.key, by: q.by, at: q.at, kind: 'asked' as const })),
    ...questionSeeds.flatMap((q) => (q.answer === null ? [] : [{ key: q.key, by: q.answer.by, at: q.answer.at, kind: 'answered' as const }])),
  ];
}
