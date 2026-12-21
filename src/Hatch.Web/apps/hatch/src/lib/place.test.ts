import { describe, expect, it } from 'vitest';
import { CLOUD, columnDroppableId, place, restorePoint, sendTo, targetStatusId } from './place';
import type { IssueCard } from '../types';

const INBOX = 1;
const TODO = 2;

const card = (
  key: string,
  statusId: number,
  rank: number,
  priority: 'normal' | 'expedited' | 'emergency' | 'low' | 'economy' | 'paused' = 'normal',
  projectPriority: 'normal' | 'expedited' | 'low' | 'paused' = 'normal',
): IssueCard => ({
  key,
  projectKey: 'AER',
  type: 'task',
  title: key,
  statusId,
  rank,
  parentKey: null,
  readyAt: null,
  dueAt: null,
  openQuestions: 0,
  assignee: null,
  claim: null,
  expedited: priority === 'expedited' || priority === 'emergency',
  priority,
  priorityOwn: priority,
  priorityFrom: null,
  preApproval: 'none',
  preApprovalOwn: 'none',
  preApprovalFrom: null,
  localModel: 'none',
  localModelOwn: 'none',
  localModelFrom: null,
  humanWork: 'agent',
  humanWorkOwn: 'inherit',
  humanWorkFrom: null,
  runnerTags: [],
  runnerTagsOwn: [],
  runnerTagsFrom: [],
  dangerousOwn: null,
  dangerous: null,
  dangerousFrom: null,
  omittedRunnersOwn: [],
  omittedRunners: [],
  express: false,
  stalledAt: null,
  stalledWhy: null,
  held: false,
  pullRequestUrl: null,
  onePr: false,
  onePrOwn: null,
  onePrFrom: null,
  createdBy: 'Britta Perry',
  projectPriority,
});

/* The board as the API hands it over: grouped by column, ranked within it. */
const board = [
  card('AER-1', INBOX, 1024),
  card('AER-2', INBOX, 2048),
  card('AER-3', INBOX, 3072),
  card('AER-9', TODO, 1024),
];

const keysIn = (issues: IssueCard[], statusId: number) =>
  issues.filter((i) => i.statusId === statusId).map((i) => i.key);

describe('targetStatusId', () => {
  it('reads a column dropped onto directly', () => {
    expect(targetStatusId(columnDroppableId(TODO), board)).toBe(TODO);
  });

  it('reads the column of the card under the cursor', () => {
    expect(targetStatusId('AER-9', board)).toBe(TODO);
  });

  it('has nothing to say about no target or an unknown one', () => {
    expect(targetStatusId(null, board)).toBeNull();
    expect(targetStatusId('AER-404', board)).toBeNull();
  });
});

describe('the dream cloud', () => {
  it('is no column, and places nothing', () => {
    expect(targetStatusId(CLOUD, board)).toBeNull();
    expect(place(board, board, 'AER-9', CLOUD)).toBeNull();
  });
});

describe('place, within a column', () => {
  it('drops a card below the one it was dragged onto when it came from above', () => {
    const placed = place(board, board, 'AER-1', 'AER-3')!;

    expect(placed.afterKey).toBe('AER-3');
    expect(placed.beforeKey).toBeNull();
    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-2', 'AER-3', 'AER-1']);
  });

  it('drops it above the one it was dragged onto when it came from below', () => {
    const placed = place(board, board, 'AER-3', 'AER-1')!;

    expect(placed.afterKey).toBeNull();
    expect(placed.beforeKey).toBe('AER-1');
    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-3', 'AER-1', 'AER-2']);
  });

  it('names both neighbours when it lands in the middle', () => {
    const placed = place(board, board, 'AER-1', 'AER-2')!;

    expect(placed.afterKey).toBe('AER-2');
    expect(placed.beforeKey).toBe('AER-3');
  });

  it('is nothing at all when a card is dropped where it already was', () => {
    expect(place(board, board, 'AER-1', 'AER-1')).toBeNull();
  });

  it('is nothing at all when there is no drop target', () => {
    expect(place(board, board, 'AER-1', null)).toBeNull();
  });
});

describe('place, across columns', () => {
  it('lands above the card it was dropped on', () => {
    const placed = place(board, board, 'AER-1', 'AER-9')!;

    expect(placed.statusId).toBe(TODO);
    expect(placed.afterKey).toBeNull();
    expect(placed.beforeKey).toBe('AER-9');
    expect(keysIn(placed.issues, TODO)).toEqual(['AER-1', 'AER-9']);
    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-2', 'AER-3']);
  });

  it('lands at the bottom when dropped on the column rather than on a card', () => {
    const placed = place(board, board, 'AER-1', columnDroppableId(TODO))!;

    expect(placed.afterKey).toBe('AER-9');
    expect(placed.beforeKey).toBeNull();
    expect(keysIn(placed.issues, TODO)).toEqual(['AER-9', 'AER-1']);
  });

  /* The move the whole droppable-per-column arrangement exists for: "put this
     in done" when done is empty and has no card to aim at. */
  it('moves into an empty column with no neighbours to name', () => {
    const placed = place(board, board, 'AER-1', columnDroppableId(99))!;

    expect(placed.statusId).toBe(99);
    expect(placed.afterKey).toBeNull();
    expect(placed.beforeKey).toBeNull();
    expect(keysIn(placed.issues, 99)).toEqual(['AER-1']);
  });

  it('moving to the bottom of its own column is still a move', () => {
    const placed = place(board, board, 'AER-1', columnDroppableId(INBOX))!;

    expect(placed.afterKey).toBe('AER-3');
    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-2', 'AER-3', 'AER-1']);
  });
});

describe('place, in a column with cards not loaded', () => {
  const limited = new Set([TODO]);

  it('sends a drop on the column to the true bottom, naming no neighbour', () => {
    const placed = place(board, board, 'AER-1', columnDroppableId(TODO), limited)!;

    expect(placed.statusId).toBe(TODO);
    expect(placed.afterKey).toBeNull();
    expect(placed.beforeKey).toBeNull();
    expect(keysIn(placed.issues, TODO)).toEqual(['AER-9', 'AER-1']);
  });

  it('leaves the same drop on an unlimited column naming the bottom card', () => {
    const placed = place(board, board, 'AER-1', columnDroppableId(TODO), new Set([INBOX]))!;

    expect(placed.afterKey).toBe('AER-9');
    expect(placed.beforeKey).toBeNull();
  });

  it('still moves the last loaded card when dropped on its own limited column', () => {
    const placed = place(board, board, 'AER-3', columnDroppableId(INBOX), new Set([INBOX]))!;

    expect(placed).not.toBeNull();
    expect(placed.afterKey).toBeNull();
    expect(placed.beforeKey).toBeNull();
    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-1', 'AER-2', 'AER-3']);
  });

  it('reads a drop on a card as it always did', () => {
    const placed = place(board, board, 'AER-1', 'AER-9', limited)!;

    expect(placed.afterKey).toBeNull();
    expect(placed.beforeKey).toBe('AER-9');
  });
});

/* The reason this is a module with tests rather than a closure in the page.
   With a filter on, the operator drops a card next to a card they can see, and
   the hidden rows in between must not be what decides where it goes. */
describe('place, with the board filtered', () => {
  const visible = [board[0], board[2], board[3]]; // AER-2 filtered out of the inbox

  it('names the visible neighbours, not the hidden ones', () => {
    const placed = place(board, visible, 'AER-1', 'AER-3')!;

    expect(placed.afterKey).toBe('AER-3');
    expect(placed.beforeKey).toBeNull();
  });

  it('leaves the hidden card on the board it paints', () => {
    const placed = place(board, visible, 'AER-1', 'AER-3')!;

    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-2', 'AER-3', 'AER-1']);
  });

  it('puts the moved card next to the visible card it was dropped on', () => {
    const placed = place(board, visible, 'AER-3', 'AER-1')!;

    expect(placed.beforeKey).toBe('AER-1');
    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-3', 'AER-1', 'AER-2']);
  });

  it('still moves a filtered-out card that was dropped onto', () => {
    const placed = place(board, visible, 'AER-1', columnDroppableId(TODO))!;

    expect(placed.statusId).toBe(TODO);
    expect(keysIn(placed.issues, TODO)).toEqual(['AER-9', 'AER-1']);
  });
});

describe('place, with the board drawn out of rank order', () => {
  // Stands in for lineage()'s grouped order: AER-2 drawn before AER-1,
  // against their own rank (AER-1 1024 < AER-2 2048). place() never reads
  // parentKey or calls lineage() itself, so the swap alone is enough.
  const visible = [board[1], board[0], board[2], board[3]];

  it('names the drawn neighbour, not the rank-ordered one', () => {
    const placed = place(board, visible, 'AER-3', 'AER-2')!;

    expect(placed.afterKey).toBeNull();
    expect(placed.beforeKey).toBe('AER-2');
  });

  it('writes the issues list back using the drawn neighbours, not rank order', () => {
    const placed = place(board, visible, 'AER-2', 'AER-1')!;

    expect(placed.afterKey).toBe('AER-1');
    expect(placed.beforeKey).toBe('AER-3');
    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-1', 'AER-2', 'AER-3']);
  });
});

/* The float, as the browser has to paint it before the refetch arrives. The
   server places the card in the column's rank order and then serves the
   expedited ones above the rest; anything here that did those two in the other
   order, or that placed by the order on screen, would put the card somewhere it
   has to jump out of a moment later. */
describe('place, with something expedited in the column', () => {
  /* AER-7 is expedited and its rank is the lowest, so it is at the top of the
     column both ways round - the ordinary case, where a card was expedited
     where it already sat. */
  const hurried = [
    card('AER-7', INBOX, 512, 'expedited'),
    card('AER-1', INBOX, 1024),
    card('AER-2', INBOX, 2048),
    card('AER-9', TODO, 1024),
  ];

  it('rests a card dropped above the expedited one below it', () => {
    // Dropped at the very top of the column: above AER-7 on screen.
    const placed = place(hurried, hurried, 'AER-2', 'AER-7')!;

    expect(placed.beforeKey).toBe('AER-7');
    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-7', 'AER-2', 'AER-1']);
  });

  it('leaves the expedited card at the top when something lands under it', () => {
    const placed = place(hurried, hurried, 'AER-2', 'AER-1')!;

    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-7', 'AER-2', 'AER-1']);
  });

  it('floats an expedited card dropped into another column to the top of it', () => {
    const placed = place(hurried, hurried, 'AER-7', columnDroppableId(TODO))!;

    // Dropped on the column, which is its bottom - and then above AER-9 all the
    // same, because the float is the last word.
    expect(placed.afterKey).toBe('AER-9');
    expect(keysIn(placed.issues, TODO)).toEqual(['AER-7', 'AER-9']);
  });

  /* The case the rank order and the order on screen come apart: AER-7 was
     expedited while it sat at the bottom, so it is drawn at the top and ranked
     last. A card dropped above it is ranked above its rank, which is below
     everything else - and that is where it has to be painted. */
  it('paints a drop above a high-ranked expedited card where the rank will put it', () => {
    const odd = [
      card('AER-7', INBOX, 4096, 'expedited'),
      card('AER-1', INBOX, 1024),
      card('AER-2', INBOX, 2048),
      card('AER-3', INBOX, 3072),
    ];

    const placed = place(odd, odd, 'AER-1', 'AER-7')!;

    expect(placed.beforeKey).toBe('AER-7');
    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-7', 'AER-2', 'AER-3', 'AER-1']);
  });
});

/* The fix issue of a failing trunk goes first among its own priority in its own
   column - ahead of rank, behind a higher priority - and a drop above it
   rests below it, as the refetch will have it. The priority itself is
   untouched, so an expedited card still goes before it. */
describe('place, with a card fixing the trunk in the column', () => {
  const fixing = (key: string, statusId: number, rank: number): IssueCard => ({
    ...card(key, statusId, rank),
    trunkFix: [{ canonical: 'example.test/repo', trunk: 'main', sha: 'abc123', since: null, checks: ['build'] }],
  });

  const outage = [
    card('AER-1', INBOX, 1024),
    card('AER-2', INBOX, 2048),
    fixing('AER-3', INBOX, 3072),
    card('AER-9', TODO, 1024),
  ];

  it('rests a card dropped above the fix card below it, in the same tier', () => {
    // The column is drawn AER-3, AER-1, AER-2: dropped at the very top.
    const drawn = [outage[2], outage[0], outage[1], outage[3]];
    const placed = place(outage, drawn, 'AER-2', 'AER-3')!;

    // Ranked between AER-1 and AER-3, it is painted where the rank puts it,
    // and the fix card stays on top - no jump when the refetch arrives.
    expect(placed.beforeKey).toBe('AER-3');
    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-3', 'AER-1', 'AER-2']);
  });

  it('leaves the fix card first when a card lands among the others', () => {
    const placed = place(outage, outage, 'AER-2', 'AER-1')!;

    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-3', 'AER-2', 'AER-1']);
  });

  it('keeps an expedited card ahead of the fix card, and rank among several fix cards', () => {
    const mixed = [
      card('AER-1', INBOX, 1024),
      fixing('AER-4', INBOX, 4096),
      fixing('AER-3', INBOX, 3072),
      card('AER-7', INBOX, 8192, 'expedited'),
      card('AER-5', INBOX, 5120),
    ];
    const placed = place(mixed, mixed, 'AER-5', 'AER-1')!;

    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-7', 'AER-3', 'AER-4', 'AER-5', 'AER-1']);
  });

  it('floats a fix card dropped into another column to the top of its tier there', () => {
    const placed = place(outage, outage, 'AER-3', columnDroppableId(TODO))!;

    expect(keysIn(placed.issues, TODO)).toEqual(['AER-3', 'AER-9']);
  });
});

/* The same float, one level up: emergency above expedited above the rest -
   the browser-side mirror of WorkControllerTests' three-level ordering. */
describe('place, with an emergency card above an expedited one', () => {
  const alarmed = [
    card('AER-7', INBOX, 512, 'expedited'),
    card('AER-1', INBOX, 1024),
    card('AER-9', INBOX, 256, 'emergency'),
    card('AER-2', INBOX, 2048),
  ];

  it('serves the emergency card above the expedited one above the rest', () => {
    const placed = place(alarmed, alarmed, 'AER-1', 'AER-9')!;

    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-9', 'AER-7', 'AER-1', 'AER-2']);
  });

  it('floats an emergency card dropped into another column above an expedited one there', () => {
    const there = [
      card('AER-7', TODO, 512, 'expedited'),
      card('AER-9', INBOX, 1024, 'emergency'),
    ];

    const placed = place(there, there, 'AER-9', columnDroppableId(TODO))!;

    // Dropped on the column, which is its rank-order bottom - and then above
    // AER-7 all the same, because the float is the last word.
    expect(placed.afterKey).toBe('AER-7');
    expect(placed.beforeKey).toBeNull();
    expect(keysIn(placed.issues, TODO)).toEqual(['AER-9', 'AER-7']);
  });
});

/* The float's other end: economy sinks below normal rather than floating
   above it. The regression this guards is place.ts#reorder dropping an
   economy card from the column entirely, because its three filters used to
   be exhaustive. */
describe('place, with an economy card below everything', () => {
  const thrifty = [
    card('AER-9', INBOX, 256, 'economy'),
    card('AER-1', INBOX, 1024),
    card('AER-2', INBOX, 2048),
  ];

  it('is not dropped from the reordered column, and sorts below the normal cards', () => {
    const placed = place(thrifty, thrifty, 'AER-1', 'AER-2')!;

    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-2', 'AER-1', 'AER-9']);
  });
});

/* Low sinks below normal and above economy - the sixth group in reorder(),
   proved the same way the economy test above proves its own group: dropped
   from the reordered column rather than sorted into it would be the same
   exhaustive-filter regression one tier up. */
describe('place, with a low card below normal and above economy', () => {
  const unhurried = [
    card('AER-9', INBOX, 256, 'low'),
    card('AER-5', INBOX, 384, 'economy'),
    card('AER-1', INBOX, 1024),
    card('AER-2', INBOX, 2048),
  ];

  it('is not dropped from the reordered column, and sorts between normal and economy', () => {
    const placed = place(unhurried, unhurried, 'AER-1', 'AER-2')!;

    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-2', 'AER-1', 'AER-9', 'AER-5']);
  });
});

/* The sink, the mirror image of the float above: a paused card drops to the
   bottom of its column regardless of rank, and a card dropped below it still
   comes to rest above it - the fifth group in reorder() is always last.
   AER-7 holds the lowest rank of the three despite sitting at the bottom on
   screen, on purpose: that is what "regardless of rank" means to prove. */
describe('place, with a paused card in the column', () => {
  const setAside = [
    card('AER-1', INBOX, 1024),
    card('AER-2', INBOX, 2048),
    card('AER-7', INBOX, 512, 'paused'),
  ];

  it('sinks the paused card below every other card regardless of rank', () => {
    const placed = place(setAside, setAside, 'AER-2', 'AER-1')!;

    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-2', 'AER-1', 'AER-7']);
  });

  it('rests a card dropped below the paused one above it, never below', () => {
    // Dropped directly onto AER-7 from above: the raw geometry asks for a
    // slot after it, same as it would for any other card - and the float
    // still carries the drop above it in what actually gets painted.
    const placed = place(setAside, setAside, 'AER-1', 'AER-7')!;

    expect(placed.afterKey).toBe('AER-7');
    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-1', 'AER-2', 'AER-7']);
  });
});

/* The same float, crossed with the project's own level - the browser-side
   mirror of Dispatch.ProjectTiers()/BoardController's fourteen-tier order: an
   expedited project's cards float above a higher-priority card in a normal
   one, and a paused project's sink below a paused card in a normal one. */
describe("place, with a project's level", () => {
  const inAHurriedProject = [
    card('AER-7', INBOX, 512, 'normal', 'expedited'),
    card('AER-1', INBOX, 1024),
    card('AER-2', INBOX, 2048),
  ];

  it('floats a card in an expedited project above a higher-priority card in a normal one', () => {
    const higherPriority = [card('AER-7', INBOX, 512, 'normal', 'expedited'), card('AER-9', INBOX, 256, 'expedited')];

    const placed = place(higherPriority, higherPriority, 'AER-9', 'AER-7')!;

    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-7', 'AER-9']);
  });

  it('rests a card dropped above the expedited project one below it', () => {
    const placed = place(inAHurriedProject, inAHurriedProject, 'AER-2', 'AER-7')!;

    expect(placed.beforeKey).toBe('AER-7');
    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-7', 'AER-2', 'AER-1']);
  });

  it('sinks a card in a paused project below a paused-priority card in the default project', () => {
    const cards = [
      card('AER-1', INBOX, 1024),
      card('AER-2', INBOX, 2048, 'paused'),
      card('AER-9', INBOX, 4096, 'normal', 'paused'),
    ];

    const placed = place(cards, cards, 'AER-1', 'AER-2')!;

    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-1', 'AER-2', 'AER-9']);
  });
});

/* The low project's band: the three tiers below the normal project's, above
   paused. Mirrors Dispatch.ProjectTiers(), where a low project is the third
   band and an emergency card still goes first. */
describe("place, with a low project's band", () => {
  it('rests a low project card dropped above a normal project card below it', () => {
    const cards = [card('AER-1', INBOX, 1024), card('AER-2', INBOX, 2048, 'normal', 'low')];

    const placed = place(cards, cards, 'AER-2', 'AER-1')!;

    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-1', 'AER-2']);
  });

  it('rests a normal project card dropped below a low project card above it', () => {
    const cards = [card('AER-1', INBOX, 1024, 'normal', 'low'), card('AER-2', INBOX, 2048)];

    const placed = place(cards, cards, 'AER-2', 'AER-1')!;

    expect(placed.issues.some((i) => i.key === 'AER-2')).toBe(true);
    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-2', 'AER-1']);
  });

  it('rests a low project card dropped below a paused card above it', () => {
    const cards = [card('AER-1', INBOX, 1024, 'paused'), card('AER-2', INBOX, 2048, 'normal', 'low')];

    const placed = place(cards, cards, 'AER-2', 'AER-1')!;

    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-2', 'AER-1']);
  });

  it('orders the band expedited, then normal, then low, then economy', () => {
    const cards = [
      card('AER-1', INBOX, 1024, 'economy', 'low'),
      card('AER-2', INBOX, 2048, 'low', 'low'),
      card('AER-3', INBOX, 3072, 'normal', 'low'),
      card('AER-4', INBOX, 4096, 'expedited', 'low'),
      card('AER-5', INBOX, 5120),
    ];

    const placed = place(cards, cards, 'AER-5', 'AER-1')!;

    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-5', 'AER-4', 'AER-3', 'AER-2', 'AER-1']);
  });

  it('keeps an emergency card in a low project with the other emergency cards', () => {
    const cards = [
      card('AER-1', INBOX, 1024),
      card('AER-2', INBOX, 2048, 'emergency', 'low'),
      card('AER-3', INBOX, 3072, 'emergency'),
    ];

    const placed = place(cards, cards, 'AER-1', columnDroppableId(INBOX))!;

    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-2', 'AER-3', 'AER-1']);
  });

  it('moves nothing when the board is read again after the drop', () => {
    const cards = [
      card('AER-1', INBOX, 1024, 'normal', 'low'),
      card('AER-2', INBOX, 2048),
      card('AER-3', INBOX, 3072, 'economy', 'low'),
      card('AER-4', INBOX, 4096, 'paused'),
    ];

    const placed = place(cards, cards, 'AER-2', 'AER-1')!;
    const again = place(placed.issues, placed.issues, 'AER-4', columnDroppableId(INBOX));

    expect(keysIn(placed.issues, INBOX)).toHaveLength(4);
    expect(placed.issues.map((i) => i.key).sort()).toEqual(['AER-1', 'AER-2', 'AER-3', 'AER-4']);
    // A card dropped where it already rests changes nothing.
    expect(again).toBeNull();
    const reread = place(placed.issues, placed.issues, 'AER-1', columnDroppableId(INBOX))!;
    expect(keysIn(reread.issues, INBOX)).toEqual(keysIn(placed.issues, INBOX));
  });
});

/* Express is routing, not a sort key (docs/hatch.md, "Express") - reorder()
   groups by priority alone and never reads it. AER-9 carries the flag and the
   highest rank in the column on purpose: a float keyed on express would carry
   it to the top regardless of rank, the same bug a float keyed on priority
   would produce, and this is the test that would catch it. */
describe('place, with an express card', () => {
  const carried = [
    { ...card('AER-9', INBOX, 4096), express: true },
    card('AER-1', INBOX, 1024),
    card('AER-2', INBOX, 2048),
  ];

  it('sorts by rank like any other normal card - express floats nothing', () => {
    const placed = place(carried, carried, 'AER-1', 'AER-2')!;

    expect(keysIn(placed.issues, INBOX)).toEqual(['AER-2', 'AER-1', 'AER-9']);
  });
});

/* A card's age was worked out for the column it was in. Dropped somewhere else,
   it must not wear that chip until the refetch says otherwise. */
describe('place, with an aged card', () => {
  const aged = (key: string, statusId: number, rank: number): IssueCard => ({
    ...card(key, statusId, rank),
    aged: true,
    enteredColumnAt: '2026-11-22T06:00:00Z',
    pausedSeconds: 60,
  });
  const issues = [aged('AER-1', INBOX, 1024), aged('AER-2', INBOX, 2048), card('AER-9', TODO, 1024)];
  const find = (placed: NonNullable<ReturnType<typeof place>>, key: string) =>
    placed.issues.find((i) => i.key === key)!;

  it('loses its age when moved to another column', () => {
    const moved = find(place(issues, issues, 'AER-1', 'AER-9')!, 'AER-1');

    expect(moved.statusId).toBe(TODO);
    expect(moved.aged).toBe(false);
    expect(moved.enteredColumnAt).toBeUndefined();
    expect(moved.pausedSeconds).toBeUndefined();
  });

  it('keeps its age when only its rank changes', () => {
    const moved = find(place(issues, issues, 'AER-1', columnDroppableId(INBOX))!, 'AER-1');

    expect(moved.aged).toBe(true);
    expect(moved.enteredColumnAt).toBe('2026-11-22T06:00:00Z');
    expect(moved.pausedSeconds).toBe(60);
  });

  it('leaves the cards it did not move alone', () => {
    expect(find(place(issues, issues, 'AER-1', 'AER-9')!, 'AER-2').aged).toBe(true);
  });
});

describe('place, when the board has moved underneath', () => {
  it('has nothing to say about a card that is no longer there', () => {
    expect(place(board, board, 'AER-404', 'AER-1')).toBeNull();
    expect(place(board, board, 'AER-1', 'AER-404')).toBeNull();
  });
});

describe('sendTo', () => {
  it('lands after the last card the board holds in the target column', () => {
    const placed = sendTo(board, 'AER-1', TODO)!;

    expect(placed.statusId).toBe(TODO);
    expect(placed.afterKey).toBe('AER-9');
    expect(placed.beforeKey).toBeNull();
    expect(keysIn(placed.issues, TODO)).toEqual(['AER-9', 'AER-1']);
  });

  it('has no afterKey into an empty column', () => {
    const placed = sendTo(board, 'AER-1', 99)!;

    expect(placed.afterKey).toBeNull();
    expect(keysIn(placed.issues, 99)).toEqual(['AER-1']);
  });

  it('is nothing at all sent to the column the card is already in', () => {
    expect(sendTo(board, 'AER-3', INBOX)).toBeNull();
  });

  it('has nothing to say about a card that is not on the board', () => {
    expect(sendTo(board, 'AER-404', TODO)).toBeNull();
  });
});

describe('restorePoint', () => {
  it('names the neighbours of a card in the middle of its column', () => {
    expect(restorePoint(board, 'AER-2')).toEqual({ statusId: INBOX, afterKey: 'AER-1', beforeKey: 'AER-3' });
  });

  it('has nothing above a card at the top', () => {
    expect(restorePoint(board, 'AER-1')).toEqual({ statusId: INBOX, afterKey: null, beforeKey: 'AER-2' });
  });

  it('has nothing below a card at the bottom', () => {
    expect(restorePoint(board, 'AER-3')).toEqual({ statusId: INBOX, afterKey: 'AER-2', beforeKey: null });
  });

  it('gives a card alone in its column no neighbours', () => {
    expect(restorePoint(board, 'AER-9')).toEqual({ statusId: TODO, afterKey: null, beforeKey: null });
  });

  it('has nothing to say about a key that is not on the board', () => {
    expect(restorePoint(board, 'AER-404')).toBeNull();
  });

  /* The board serves the expedited card first, but the server places by rank:
     AER-3 is drawn at the top of its column and is still the bottom of it. */
  it('reads rank and not the order the board draws', () => {
    const served = [card('AER-3', INBOX, 3072, 'expedited'), card('AER-1', INBOX, 1024), card('AER-2', INBOX, 2048)];

    expect(restorePoint(served, 'AER-3')).toEqual({ statusId: INBOX, afterKey: 'AER-2', beforeKey: null });
    expect(restorePoint(served, 'AER-1')).toEqual({ statusId: INBOX, afterKey: null, beforeKey: 'AER-2' });
  });

  /* The filter hides cards from the drop, never from the column: the server
     orders over all of it, so a hidden neighbour is still the neighbour. The
     function is given every card and has no filter to apply. */
  it('counts a card the filter would hide', () => {
    const all = [card('AER-1', INBOX, 1024), { ...card('AER-2', INBOX, 2048), readyAt: '2999-01-01' }, card('AER-3', INBOX, 3072)];

    expect(restorePoint(all, 'AER-3')?.afterKey).toBe('AER-2');
  });
});
