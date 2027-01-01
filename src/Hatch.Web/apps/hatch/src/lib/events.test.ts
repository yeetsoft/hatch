import { describe, expect, it } from 'vitest';
import { describe as describeEvent, kindBadge, short } from './events';
import type { IssueEvent } from '../types';

const event = (over: Partial<IssueEvent> = {}): IssueEvent => ({
  id: 1,
  actor: 'Nathan',
  kind: 'status_changed',
  payload: { from: 'Backlog', to: 'To Do' },
  at: '2026-09-28T00:00:00Z',
  ...over,
});

describe('describe', () => {
  it("says a mark was set on an owner's allowance, and by which key", () => {
    const payload = { from: 'inherit', to: 'preapproved', member: 'Sam', via: 'allowance', key: 'ci' };
    expect(describeEvent(event({ kind: 'pre_approval_changed', payload }))).toBe("inherit → preapproved, on Sam's allowance, by ci");
    expect(describeEvent(event({ kind: 'design_changed', payload: { ...payload, from: false, to: true } }))).toBe(
      "false → true, on Sam's allowance, by ci",
    );
  });

  it('says a mark to split was set, and how it ended', () => {
    expect(describeEvent(event({ kind: 'split_asked', payload: { questionId: 12 } }))).toBe('asked for a split, on question 12');
    expect(describeEvent(event({ kind: 'split_asked', payload: null }))).toBe('asked for a split');
    expect(describeEvent(event({ kind: 'split_unasked', payload: { reason: 'answered' } }))).toBe(
      'the request to split ended: the question was answered',
    );
    expect(describeEvent(event({ kind: 'split_unasked', payload: { reason: 'withdrawn' } }))).toBe('the request to split ended: taken back');
    expect(describeEvent(event({ kind: 'split_unasked', payload: { reason: 'something new' } }))).toBe(
      'the request to split ended: something new',
    );
    expect(describeEvent(event({ kind: 'split_unasked', payload: null }))).toBe('the request to split ended');
    expect(describeEvent(event({ kind: 'split_declined', payload: null }))).toBe('declined to split');
  });

  it('says what the tool said on a release that carried a failure', () => {
    expect(
      describeEvent(event({ kind: 'claim_released', payload: { failure: 'agent-signed-out', failureWhy: 'please log in' } })),
    ).toBe('the tool said: please log in');
    expect(describeEvent(event({ kind: 'claim_released', payload: { failure: 'signing' } }))).toBe('');
  });

  it('draws a release with no failure as it always was', () => {
    expect(describeEvent(event({ kind: 'claim_released', payload: { from: 'a', to: 'b' } }))).toBe('a → b');
  });

  it('says a runner recused itself, with the reason whole', () => {
    const reason = 'x'.repeat(150);
    expect(
      describeEvent(event({ actor: 'zim', kind: 'runner_omitted', payload: { runner: 'zim', reason, from: null } })),
    ).toBe(`zim recused itself: ${reason}`);
  });

  it('says a recusal with no reason, and not as none to none', () => {
    expect(describeEvent(event({ actor: 'zim', kind: 'runner_omitted', payload: { runner: 'zim', reason: null, from: null } }))).toBe(
      'zim recused itself',
    );
  });

  it('says an omission another key made, with and without a reason', () => {
    expect(
      describeEvent(event({ actor: 'Nathan', kind: 'runner_omitted', payload: { runner: 'zim', reason: 'no gpu', from: null } })),
    ).toBe('zim omitted: no gpu');
    expect(describeEvent(event({ actor: 'Nathan', kind: 'runner_omitted', payload: { runner: 'zim' } }))).toBe('zim omitted');
  });

  it('says a move ended a recusal, and a lift by hand as a lift', () => {
    expect(describeEvent(event({ kind: 'runner_omission_lifted', payload: { runner: 'zim', moved: 'In Review' } }))).toBe(
      "zim's recusal ended when the ticket moved to In Review",
    );
    expect(describeEvent(event({ kind: 'runner_omission_lifted', payload: { runner: 'zim' } }))).toBe("zim's omission lifted");
  });

  it('marks a hop with express, after the ordinary from/to', () => {
    expect(
      describeEvent(
        event({ kind: 'status_changed', payload: { from: 'Backlog', to: 'To Do', express: true } }),
      ),
    ).toBe('Backlog → To Do, express');
  });

  it('marks a hop with parent pulled, after the ordinary from/to', () => {
    expect(
      describeEvent(
        event({ kind: 'status_changed', payload: { from: 'To Do', to: 'In Progress', pulled: true } }),
      ),
    ).toBe('To Do → In Progress, parent pulled');
  });

  it('marks a hop with epic, after the ordinary from/to', () => {
    expect(
      describeEvent(
        event({ kind: 'status_changed', payload: { from: 'To Do', to: 'In Progress', epic: true } }),
      ),
    ).toBe('To Do → In Progress, epic');
  });

  it('marks a hop under a running epic, naming it, after the ordinary from/to', () => {
    expect(
      describeEvent(
        event({ kind: 'status_changed', payload: { from: 'Backlog', to: 'To Do', under: 'HA-86' } }),
      ),
    ).toBe('Backlog → To Do, under HA-86');
  });

  it('marks a hop sent back for its brief, after the ordinary from/to', () => {
    expect(
      describeEvent(
        event({
          kind: 'status_changed',
          payload: { from: 'In Progress', to: 'To Do', sendback: true, length: 9000, limit: 8000 },
        }),
      ),
    ).toBe('In Progress → To Do, sent back - brief is 9000 characters, limit 8000');
  });

  it('marks a hop with pre-approved, after the ordinary from/to', () => {
    expect(
      describeEvent(
        event({ kind: 'status_changed', payload: { from: 'In Review', to: 'Done', preapproved: true } }),
      ),
    ).toBe('In Review → Done, pre-approved');
  });

  it("marks a close the project's setting made, after the ordinary from/to", () => {
    expect(
      describeEvent(
        event({ kind: 'status_changed', payload: { from: 'In Review', to: 'Done', approved: 'setting' } }),
      ),
    ).toBe("In Review → Done, closed by the project's setting");
  });

  it("marks a close the project's no-code setting made, after the ordinary from/to", () => {
    expect(
      describeEvent(
        event({ kind: 'status_changed', payload: { from: 'In Review', to: 'Done', approved: 'nocode' } }),
      ),
    ).toBe("In Review → Done, closed by the project's no-code setting");
  });

  it('marks a passing check as an approval, after the ordinary from/to', () => {
    expect(
      describeEvent(
        event({ kind: 'status_changed', payload: { from: 'Review', to: 'Merges', approved: 'check' } }),
      ),
    ).toBe('Review → Merges, approved by a passing check');
  });

  it('reads an old express_changed row as the words it toggled', () => {
    expect(
      describeEvent(event({ kind: 'express_changed', payload: { from: false, to: true } })),
    ).toBe('Not express → Express');
  });

  it('reads an old created row that inherited express from its parent', () => {
    expect(
      describeEvent(
        event({ kind: 'created', payload: { type: 'story', title: 'A story', expressFrom: 'AER-12' } }),
      ),
    ).toBe('express, inherited from AER-12');
  });

  it('names a project move that carried its descendants with it', () => {
    expect(
      describeEvent(
        event({ kind: 'project_changed', payload: { from: 'HA-12', to: 'OTHER-4', descendants: 3 } }),
      ),
    ).toBe('HA-12 → OTHER-4, 3 more moved with it');
  });

  it('leaves a project move with no descendants unchanged', () => {
    expect(
      describeEvent(event({ kind: 'project_changed', payload: { from: 'HA-12', to: 'OTHER-4' } })),
    ).toBe('HA-12 → OTHER-4');
  });

  it('leaves a plain status_changed unchanged', () => {
    expect(describeEvent(event({ kind: 'status_changed', payload: { from: 'Backlog', to: 'To Do' } }))).toBe(
      'Backlog → To Do',
    );
  });

  it('describes a status_changed carrying column ids the same as one with names only', () => {
    expect(
      describeEvent(
        event({ kind: 'status_changed', payload: { from: 'Backlog', to: 'To Do', fromId: 7, toId: 2 } }),
      ),
    ).toBe('Backlog → To Do');
  });

  it('leaves a plain created unchanged', () => {
    expect(describeEvent(event({ kind: 'created', payload: { type: 'story', title: 'A story' } }))).toBe('');
  });

  it('draws an override as the WIP limit it crossed', () => {
    expect(
      describeEvent(event({ kind: 'wip_overridden', payload: { limit: 5, load: 6, to: 'In Progress' } })),
    ).toBe('overrode the WIP limit — 6 of 5 into In Progress');
  });

  it('names an epic wip limit set, with the unset side read as no limit', () => {
    expect(
      describeEvent(event({ kind: 'wip_limit_changed', payload: { from: null, to: 3 } })),
    ).toBe('stories at once: no limit → 3');
  });

  it('names an epic wip limit changed from one number to another', () => {
    expect(
      describeEvent(event({ kind: 'wip_limit_changed', payload: { from: 2, to: 3 } })),
    ).toBe('stories at once: 2 → 3');
  });

  it('names an epic wip limit cleared, with the unset side read as no limit', () => {
    expect(
      describeEvent(event({ kind: 'wip_limit_changed', payload: { from: 3, to: null } })),
    ).toBe('stories at once: 3 → no limit');
  });

  it('names a human note set, changed and cleared, and never prints [object Object]', () => {
    const note = { do: 'Write the letter.', minutes: 20, with: 'Letters' };
    expect(describeEvent(event({ kind: 'human_note_changed', payload: { from: null, to: note } }))).toBe(
      'none → Write the letter., 20 min, with Letters',
    );
    expect(
      describeEvent(event({ kind: 'human_note_changed', payload: { from: note, to: { do: null, minutes: 5, with: null } } })),
    ).toBe('Write the letter., 20 min, with Letters → 5 min');
    expect(describeEvent(event({ kind: 'human_note_changed', payload: { from: note, to: null } }))).toBe(
      'Write the letter., 20 min, with Letters → none',
    );
  });

  it('names the runner that stopped answering and when, for a lapsed takeover', () => {
    expect(
      describeEvent(
        event({
          kind: 'claim_lapsed',
          payload: { from: 'Jeff Winger on here:/checkouts/one', heardAt: '2026-09-28T00:00:00Z' },
        }),
      ),
    ).toBe('Jeff Winger on here:/checkouts/one stopped answering, last heard from 2026-09-28T00:00:00Z');
  });

  it('names why a stall left the ticket where it was found', () => {
    expect(describeEvent(event({ kind: 'stalled', payload: { why: 'left where it was found' } }))).toBe(
      'left where it was found',
    );
  });

  it('says the board declined a stall mark because the session spent nothing', () => {
    expect(
      describeEvent(
        event({ kind: 'stall_declined', payload: { why: 'left where it was found', because: 'spent_nothing' } }),
      ),
    ).toBe('No stall mark: the session spent nothing (the runner said: left where it was found)');
  });

  it('says it without the runner\'s sentence when there was none', () => {
    expect(describeEvent(event({ kind: 'stall_declined', payload: { why: null, because: 'spent_nothing' } }))).toBe(
      'No stall mark: the session spent nothing',
    );
  });

  it('draws a held event as blank - the badge already says held', () => {
    expect(describeEvent(event({ kind: 'held', payload: { from: false, to: true } }))).toBe('');
  });

  it('draws a resumed event as blank', () => {
    expect(describeEvent(event({ kind: 'resumed', payload: { from: true, to: false } }))).toBe('');
  });

  it('names the runner and who ordered it, for an order placed from the Runners page', () => {
    expect(
      describeEvent(event({ kind: 'ordered', payload: { runner: 'here:/checkouts/one', by: 'Nathan' } })),
    ).toBe('ordered here:/checkouts/one to work, by Nathan');
  });

  it('draws an ordered event with a malformed payload as blank', () => {
    expect(describeEvent(event({ kind: 'ordered', payload: { runner: 'here:/checkouts/one' } }))).toBe('');
  });
});

describe('describe, capability events', () => {
  it('says where an added capability went, and what it said', () => {
    expect(
      describeEvent(event({ kind: 'capability_added', payload: { id: 4, position: 2, statement: 'Reads in order' } })),
    ).toBe('added as #2: Reads in order');
  });

  it('says where a removed capability stood', () => {
    expect(
      describeEvent(event({ kind: 'capability_removed', payload: { id: 4, position: 3, statement: 'Gone now' } })),
    ).toBe('removed from #3: Gone now');
  });

  it('says which line of an edit changed', () => {
    const edit = (to: { statement: string; howToTell: string }) =>
      event({
        kind: 'capability_edited',
        payload: { id: 4, position: 1, from: { statement: 'was', howToTell: 'how was' }, to },
      });

    expect(describeEvent(edit({ statement: 'is', howToTell: 'how was' }))).toBe('#1: statement changed, now is');
    expect(describeEvent(edit({ statement: 'was', howToTell: 'how is' }))).toBe('#1: how to tell changed, now was');
    expect(describeEvent(edit({ statement: 'is', howToTell: 'how is' }))).toBe(
      '#1: statement and how to tell changed, now is',
    );
  });

  it('counts a changed name in an edit, and not an absent one on an older event', () => {
    const edit = (from: object, to: object) =>
      event({ kind: 'capability_edited', payload: { id: 4, position: 2, from, to } });

    expect(
      describeEvent(
        edit(
          { statement: 'a', howToTell: 'h', name: null },
          { statement: 'b', howToTell: 'h', name: 'Orders' },
        ),
      ),
    ).toBe('#2: statement and name changed, now b');
    expect(
      describeEvent(edit({ statement: 'a', howToTell: 'h' }, { statement: 'b', howToTell: 'h', name: null })),
    ).toBe('#2: statement changed, now b');
  });

  it('words a name given to a capability, and one cleared', () => {
    expect(
      describeEvent(event({ kind: 'capability_named', payload: { id: 4, position: 3, from: null, to: 'Orders by phone' } })),
    ).toBe('#3: named "Orders by phone"');
    expect(
      describeEvent(event({ kind: 'capability_named', payload: { id: 4, position: 3, from: 'Orders by phone', to: null } })),
    ).toBe('#3: name cleared');
  });

  it('counts the capabilities a reorder moved', () => {
    expect(describeEvent(event({ kind: 'capability_moved', payload: { from: [1, 2, 3], to: [1, 3, 2] } }))).toBe(
      '2 of 3 capabilities moved',
    );
  });

  it('counts the capabilities an epic serves, now and before', () => {
    expect(describeEvent(event({ kind: 'serves_changed', payload: { from: [], to: [4, 5] } }))).toBe(
      'serves 2 capabilities, was 0',
    );
    expect(describeEvent(event({ kind: 'serves_changed', payload: { from: [4, 5], to: [5] } }))).toBe(
      'serves 1 capability, was 2',
    );
  });

  it('says a capability was judged, and at what sha', () => {
    expect(
      describeEvent(
        event({
          kind: 'capability_judged',
          payload: { id: 4, position: 2, verdict: 'holds', sha: 'abc1234def', author: 'Nathan' },
        }),
      ),
    ).toBe('#2 judged holds at abc1234');
  });

  it('draws a capability_judged event with a malformed payload as blank', () => {
    expect(describeEvent(event({ kind: 'capability_judged', payload: { id: 4 } }))).toBe('');
  });

  it('says what a change outcome recorded on this epic, and why', () => {
    expect(
      describeEvent(
        event({
          kind: 'change_outcome_recorded',
          payload: { ambition: 'AER-12', changeEventId: 9, outcome: 'carries_on', why: 'still needed' },
        }),
      ),
    ).toBe('change to AER-12: carries on - still needed');

    expect(
      describeEvent(
        event({
          kind: 'change_outcome_recorded',
          payload: { ambition: 'AER-12', changeEventId: 9, outcome: 'not_touched', why: 'unaffected' },
        }),
      ),
    ).toBe('change to AER-12: not touched - unaffected');

    expect(
      describeEvent(
        event({
          kind: 'change_outcome_recorded',
          payload: { ambition: 'AER-12', changeEventId: 9, outcome: 'serves_nothing', why: 'capability removed' },
        }),
      ),
    ).toBe('change to AER-12: serves nothing - capability removed');
  });

  it('draws a change_outcome_recorded event with a malformed payload as blank', () => {
    expect(describeEvent(event({ kind: 'change_outcome_recorded', payload: { ambition: 'AER-12', outcome: 'fine' } }))).toBe('');
    expect(describeEvent(event({ kind: 'change_outcome_recorded', payload: { outcome: 'carries_on' } }))).toBe('');
  });

  it('says what a person decided about a change outcome on this epic', () => {
    expect(
      describeEvent(event({ kind: 'change_decided', payload: { ambition: 'AER-12', changeEventId: 9, decision: 'shelve' } })),
    ).toBe('change to AER-12: shelved');

    expect(
      describeEvent(event({ kind: 'change_decided', payload: { ambition: 'AER-12', changeEventId: 9, decision: 'keep' } })),
    ).toBe('change to AER-12: kept running');
  });

  it('draws a change_decided event with a malformed payload as blank', () => {
    expect(describeEvent(event({ kind: 'change_decided', payload: { ambition: 'AER-12', decision: 'drop' } }))).toBe('');
    expect(describeEvent(event({ kind: 'change_decided', payload: { decision: 'keep' } }))).toBe('');
  });
});

describe('describe, an answer', () => {
  /* An answer carries { questionId }, and { via } when it came from outside the
     page and a key. The history reads only the keys it names, so a row with the
     new field reads the same as every row before it. */
  it('reads an answered row the same with and without where it came from', () => {
    const plain = describeEvent(event({ kind: 'answered', payload: { questionId: 42 } }));
    const fromChat = describeEvent(event({ kind: 'answered', payload: { questionId: 42, via: 'slack' } }));
    expect(fromChat).toBe(plain);
  });

  it('reads an old answered row that has no payload at all', () => {
    expect(() => describeEvent(event({ kind: 'answered', payload: null }))).not.toThrow();
  });
});

describe('describe, a repeat ask', () => {
  const asked = (payload: Record<string, unknown> | null) => describeEvent(event({ kind: 'repeat_asked', payload }));

  it('names who asked and the meeting', () => {
    expect(asked({ askedBy: { name: 'Dana', personId: null }, meeting: 'Fernhill weekly' })).toBe('by Dana in Fernhill weekly');
  });

  it('names either half alone', () => {
    expect(asked({ askedBy: { name: 'Dana', personId: null }, meeting: null })).toBe('by Dana');
    expect(asked({ askedBy: null, meeting: 'Fernhill weekly' })).toBe('in Fernhill weekly');
  });

  it('says nothing where the ask named neither, or has no payload', () => {
    expect(asked({ askedBy: null, meeting: null })).toBe('');
    expect(asked(null)).toBe('');
  });
});

describe('short', () => {
  it('reads null and undefined as none', () => {
    expect(short(null)).toBe('none');
    expect(short(undefined)).toBe('none');
  });

  it('cuts a long value rather than wrapping it', () => {
    const long = 'x'.repeat(80);
    expect(short(long)).toBe(`${'x'.repeat(60)}…`);
  });
});

describe('describe, title level events', () => {
  it('says the two words and what the new level allows', () => {
    expect(describeEvent(event({ kind: 'title_level_changed', payload: { from: 'tidy', to: 'locked' } }))).toBe(
      'Tidy → Locked: a session may not change it',
    );
    expect(describeEvent(event({ kind: 'title_level_changed', payload: { from: 'locked', to: 'rewrite' } }))).toBe(
      'Locked → Rewrite: a session may give it a new title',
    );
  });

  it('reads a row with no sides as blank rather than throwing', () => {
    expect(describeEvent(event({ kind: 'title_level_changed', payload: null }))).toBe('');
  });

  it('keeps a name it does not know', () => {
    expect(describeEvent(event({ kind: 'title_level_changed', payload: { from: 'tidy', to: 'odd' } }))).toBe('Tidy → odd');
  });
});

describe('describe, category events', () => {
  it('says the two words', () => {
    expect(describeEvent(event({ kind: 'category_changed', payload: { from: 'none', to: 'bug' } }))).toBe('None → Bug');
    expect(describeEvent(event({ kind: 'category_changed', payload: { from: 'bug', to: 'feature' } }))).toBe('Bug → Feature');
  });

  it('reads a row with no sides as blank rather than throwing', () => {
    expect(describeEvent(event({ kind: 'category_changed', payload: null }))).toBe('');
  });

  it('keeps a name it does not know', () => {
    expect(describeEvent(event({ kind: 'category_changed', payload: { from: 'none', to: 'odd' } }))).toBe('None → odd');
  });
});

describe('describe, a question the board settled', () => {
  const settled = (payload: Record<string, unknown>) =>
    describeEvent(event({ kind: 'question_level_changed', payload: { from: 'hold', to: 'build', ...payload } }));

  it('names what the board went ahead on', () => {
    expect(settled({ option: 'per-node', needsPerson: false })).toBe('hold → build, went ahead on per-node');
  });

  it('says where the recommendation needed a person', () => {
    expect(settled({ option: 'skip', needsPerson: true })).toBe(
      'hold → build, went ahead on skip: the recommendation needed a person',
    );
  });

  it('says only the two levels where no option is recorded', () => {
    expect(settled({})).toBe('hold → build');
  });
});

describe('describe, a split of the two texts', () => {
  const split = (from: object | undefined, to: object | undefined) =>
    describeEvent(event({ kind: 'texts_split', payload: { from, to } }));

  it('says the session text became the Specification where none was held', () => {
    expect(split({ description: 'S', specification: '' }, { description: 'P', specification: 'S' })).toBe(
      "the session's description became the Specification, and the person's last description came back",
    );
    expect(split({ description: 'S', specification: '  \n' }, { description: 'P', specification: 'S' })).toBe(
      "the session's description became the Specification, and the person's last description came back",
    );
  });

  it('says the held Specification was kept where one was', () => {
    expect(split({ description: 'S', specification: 'Held' }, { description: 'P', specification: 'Held' })).toBe(
      "the person's last description came back, and the Specification it held was kept",
    );
  });

  it('says no description was found where it came back empty', () => {
    expect(split({ description: 'S', specification: '' }, { description: '', specification: 'S' })).toBe(
      "the session's description became the Specification, and no person's description was found",
    );
    expect(split({ description: 'S', specification: 'Held' }, { description: ' ', specification: 'Held' })).toBe(
      "the Specification it held was kept, and no person's description was found",
    );
  });

  it('draws nothing for a payload missing a side, and never an arrow', () => {
    expect(split(undefined, undefined)).toBe('');
    expect(split({ description: 'S', specification: '' }, undefined)).toBe('');
    expect(describeEvent(event({ kind: 'texts_split', payload: null }))).toBe('');
  });
});

describe('describe, a put-back of the two texts', () => {
  it('says both texts were put back, naming operator', () => {
    expect(describeEvent(event({ kind: 'texts_put_back', payload: { from: { description: 'S', specification: 'P' }, to: { description: 'P', specification: '' } } }))).toBe(
      'both texts were put back as they stood before the split, since part of the history was written under "operator"',
    );
  });
});

describe('describe, pick events', () => {
  it('says each half of a pick that changed', () => {
    expect(
      describeEvent(
        event({
          kind: 'planning_pick_changed',
          payload: { model: { from: 'opus', to: 'haiku' }, effort: { from: null, to: 'low' } },
        }),
      ),
    ).toBe('model opus → haiku, effort none → low');
  });

  it('says only the half that changed', () => {
    expect(
      describeEvent(event({ kind: 'coding_pick_changed', payload: { effort: { from: 'high', to: null } } })),
    ).toBe('effort high → none');
  });
});

describe('kindBadge', () => {
  it('badges a title level change as title level, never title level changed', () => {
    expect(kindBadge('title_level_changed')).toBe('title level');
  });

  it('badges a category change as category', () => {
    expect(kindBadge('category_changed')).toBe('category');
  });

  it('badges a split of the texts as texts split', () => {
    expect(kindBadge('texts_split')).toBe('texts split');
  });

  it('badges a put-back of the texts as texts put back', () => {
    expect(kindBadge('texts_put_back')).toBe('texts put back');
  });

  it('draws every other kind as it always was', () => {
    expect(kindBadge('local_model_changed')).toBe('local model changed');
  });
});
