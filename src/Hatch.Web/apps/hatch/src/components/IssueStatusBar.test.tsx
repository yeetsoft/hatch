import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { IssueStatusBar } from './IssueStatusBar';
import type { AssigneeDirectory, Issue, Status } from '../types';

const directory = (kind: 'person' | 'key' = 'person'): AssigneeDirectory => ({
  me: { kind, id: 'ada', name: 'Ada' },
  assignees: [],
});

const status = { id: 1, name: 'In Progress', color: '#3b82f6' } as Status;

const issue = (over: Partial<Issue> = {}): Issue =>
  ({
    key: 'HA-14',
    statusId: 1,
    priority: 'normal',
    priorityOwn: 'normal',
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
    titleLevel: 'tidy',
    titleStandIn: false,
    childKeys: [],
    ...over,
  }) as Issue;

const render = (i: Issue, d: AssigneeDirectory, onSplit?: () => void) =>
  renderToStaticMarkup(
    <IssueStatusBar
      issue={i}
      statuses={[status]}
      directory={d}
      canApprove={false}
      priorityBusy={false}
      preApprovalBusy={false}
      localModelBusy={false}
      humanWorkBusy={false}
      designBusy={false}
      trunkFixBusy={false}
      titleLevelBusy={false}
      categoryBusy={false}
      onMove={() => {}}
      onSplit={onSplit}
      blocked={() => null}
      onPriority={() => {}}
      onPreApproval={() => {}}
      onLocalModel={() => {}}
      onHumanWork={() => {}}
      onDesign={() => {}}
      onTrunkFix={() => {}}
      onTitleLevel={() => {}}
      onCategory={() => {}}
    />,
  );

describe('IssueStatusBar', () => {
  it('reads Status, Priority, Pre-approval, Local model, Human work, Design, Fixes the trunk, Title level, Category left to right, each a closed pill of the large size', () => {
    const html = render(issue(), directory());

    const at = ['>Status<', '>Priority<', '>Pre-approval<', '>Local model<', '>Human work<', '>Design<', '>Fixes the trunk<', '>Title level<', '>Category<'].map((label) =>
      html.indexOf(label),
    );
    expect(at.every((i) => i >= 0)).toBe(true);
    expect(at).toEqual([...at].sort((a, b) => a - b));

    expect(html.match(/aria-expanded="false"/g)).toHaveLength(8);
    expect(html).toContain('hatch-status-pill-lg');
    expect(html).toContain('hatch-priority-pill-lg');
    expect(html).toContain('hatch-preapproval-pill-lg');
    expect(html).toContain('hatch-localmodel-pill-lg');
    expect(html).toContain('hatch-humanwork-pill-lg');
    expect(html).toContain('hatch-design-pill-lg');
    expect(html).toContain('No design');
    expect(html).toContain('type="checkbox"');
    expect(html).toContain('hatch-titlelevel-pill-lg');
    expect(html).toContain('Title level: Tidy. Set HA-14&#x27;s title level');
    expect(html).toContain('hatch-category-pill-lg');
  });

  it('says where an inherited level came from', () => {
    const html = render(
      issue({ priority: 'expedited', priorityFrom: 'HA-1', preApproval: 'express', preApprovalFrom: 'HA-2' }),
      directory(),
    );

    expect(html).toContain('Priority: Expedited, inherited from HA-1');
    expect(html).toContain('Pre-approval: Express, inherited from HA-2');
  });

  it('draws the effective level and where it came from for an issue set to inherit', () => {
    const html = render(issue({ priority: 'expedited', priorityOwn: 'inherit', priorityFrom: 'HA-1' }), directory());

    expect(html).toContain('Priority: Expedited, inherited from HA-1');
    expect(html).not.toContain('Priority: Inherit');
  });

  it('draws the effective pre-approval level and where it came from for an issue set to inherit', () => {
    const html = render(
      issue({ preApproval: 'express', preApprovalOwn: 'inherit', preApprovalFrom: 'HA-2' }),
      directory(),
    );

    expect(html).toContain('Pre-approval: Express, inherited from HA-2');
    expect(html).not.toContain('Pre-approval: Inherit');
  });

  it('says where an inherited local-model level came from', () => {
    const html = render(issue({ localModel: 'prefer', localModelFrom: 'HA-3' }), directory());

    expect(html).toContain('Local model: Prefer, inherited from HA-3');
  });

  it('says where an inherited human-work value came from', () => {
    const html = render(issue({ humanWork: 'human', humanWorkFrom: 'HA-4' }), directory());

    expect(html).toContain('Human work: Human, inherited from HA-4');
  });

  it('says where an inherited local value came from, and the word alone when own', () => {
    const inherited = render(issue({ humanWork: 'local', humanWorkFrom: 'HA-4' }), directory());
    expect(inherited).toContain('Human work: Local, inherited from HA-4');
    const own = render(issue({ humanWork: 'local', humanWorkOwn: 'local' }), directory());
    expect(own).toContain('Human work: Local.');
    expect(own).not.toContain('Human work: Local, inherited');
  });

  it('gives a key-holder the words and nothing to press for the three levels', () => {
    const html = render(
      issue({
        priority: 'expedited',
        priorityFrom: 'HA-1',
        preApproval: 'express',
        preApprovalFrom: 'HA-2',
        localModel: 'require',
        localModelFrom: 'HA-3',
        humanWork: 'human',
        humanWorkFrom: 'HA-4',
      }),
      directory('key'),
    );

    expect(html).toContain('hatch-priority-said');
    expect(html).toContain('Expedited · inherited from HA-1');
    expect(html).toContain('hatch-preapproval-said');
    expect(html).toContain('Express · inherited from HA-2');
    expect(html).toContain('hatch-localmodel-said');
    expect(html).toContain('Require · inherited from HA-3');
    expect(html).toContain('hatch-humanwork-said');
    expect(html).toContain('Human · inherited from HA-4');
    expect(html).not.toContain('hatch-localmodel-pill');
    expect(html).not.toContain('hatch-priority-pill');
    expect(html).not.toContain('hatch-preapproval-pill');
    expect(html).not.toContain('hatch-humanwork-pill');
  });
});

describe('IssueStatusBar, title level', () => {
  it('wears the level word on a pill of its own, with the word on the label', () => {
    const html = render(issue({ titleLevel: 'locked' }), directory());

    expect(html).toContain('Title level: Locked');
    expect(html).toContain('hatch-titlelevel-pill');
    expect(html).not.toContain('hatch-titlelevel-band');
  });

  it('reads tidy where the board sent no level', () => {
    const html = render(issue({ titleLevel: undefined }), directory());

    expect(html).toContain('Title level: Tidy');
  });

  it('gives a key holder the word and no button for it', () => {
    const html = render(issue({ titleLevel: 'rewrite' }), directory('key'));

    expect(html).toContain('hatch-titlelevel-said');
    expect(html).toContain('Rewrite');
    expect(html).not.toContain('hatch-titlelevel-pill');
    expect(html).not.toContain('Set HA-14&#x27;s title level');
  });
});

describe('IssueStatusBar, category', () => {
  it('wears the category word on a pill of its own, after Title level, with the word on the label', () => {
    const html = render(issue({ category: 'bug' }), directory());

    expect(html).toContain('Category: Bug');
    expect(html).toContain('hatch-category-pill');
    expect(html).not.toContain('hatch-category-band');
    expect(html.indexOf('>Title level<')).toBeLessThan(html.indexOf('>Category<'));
    expect(html.indexOf('>Category<')).toBeLessThan(html.indexOf('hatch-category-pill'));
  });

  it('reads none where the board sent no category', () => {
    expect(render(issue({ category: undefined }), directory())).toContain('Category: None');
  });

  it('is a button for a key holder too, since the API lets a key set it', () => {
    const html = render(issue({ category: 'feature' }), directory('key'));

    expect(html).toContain('Category: Feature');
    expect(html).toContain('Set HA-14&#x27;s category');
  });

  describe('Split', () => {
    const pressed = (html: string) => html.includes('>Split</button>');

    it('is beside the status on an open epic', () => {
      const html = render(issue({ type: 'epic' }), directory(), () => {});

      expect(pressed(html)).toBe(true);
      expect(html.indexOf('>Split<')).toBeLessThan(html.indexOf('>Priority<'));
    });

    it('is on an open ticket with nothing under it, or that the board calls stuck, and on no other', () => {
      const parent = { type: 'story' as const, childKeys: ['HA-15'] };
      expect(pressed(render(issue({ type: 'story' }), directory(), () => {}))).toBe(true);
      expect(pressed(render(issue({ ...parent, stuck: 'A person has to answer.' }), directory(), () => {}))).toBe(true);
      expect(pressed(render(issue({ ...parent, stuck: null }), directory(), () => {}))).toBe(false);
      expect(pressed(render(issue({ type: 'story', childBeyondScope: true }), directory(), () => {}))).toBe(false);
    });

    it('is not on an epic that has stopped, or where the page gave no way to split', () => {
      const done = { ...status, isTerminal: true } as Status;
      const html = renderToStaticMarkup(
        <IssueStatusBar
          issue={issue({ type: 'epic' })}
          statuses={[done]}
          directory={directory()}
          canApprove={false}
          priorityBusy={false}
          preApprovalBusy={false}
          localModelBusy={false}
          humanWorkBusy={false}
          designBusy={false}
          trunkFixBusy={false}
          titleLevelBusy={false}
          categoryBusy={false}
          onMove={() => {}}
          onSplit={() => {}}
          blocked={() => null}
          onPriority={() => {}}
          onPreApproval={() => {}}
          onLocalModel={() => {}}
          onHumanWork={() => {}}
          onDesign={() => {}}
          onTrunkFix={() => {}}
          onTitleLevel={() => {}}
          onCategory={() => {}}
        />,
      );

      expect(pressed(html)).toBe(false);
      expect(pressed(render(issue({ type: 'epic' }), directory()))).toBe(false);
    });
  });
});
