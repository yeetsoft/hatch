import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { BulkChange, BulkOutcome, BulkParentChoice } from './BulkChange';
import { EMPTY_FORM, KEEP, PICK } from '../lib/bulk';
import type { IssueBulkResult, IssueCard, Project, Status } from '../types';

/* No DOM runner: the form is rendered from props, the way TimelinePage.test.tsx does it. */

describe('BulkParentChoice', () => {
  const cards = [{ key: 'AER-9', title: 'Long closed epic', type: 'epic' }] as IssueCard[];
  const render = (value: string): string =>
    renderToStaticMarkup(
      <BulkParentChoice
        value={value}
        onChange={() => {}}
        selectLabel="Parent change"
        pickerLabel="Parent change issue"
        keepLabel="— leave alone —"
        candidates={cards}
        scopeIds={[1]}
      />,
    );

  it('offers the two fixed choices and "An issue"', () => {
    const html = render(KEEP);
    expect(html).toContain('— leave alone —');
    expect(html).toContain('— no parent —');
    expect(html).toContain('An issue');
    expect(html).toContain('aria-label="Parent change"');
  });

  it('draws the picker only once "An issue" is chosen', () => {
    expect(render(KEEP)).not.toContain('hatch-issue-picker');
    expect(render('')).not.toContain('hatch-issue-picker');
    expect(render(PICK)).toContain('hatch-issue-picker');
    expect(render('AER-9')).toContain('hatch-issue-picker');
  });

  it('asks for a pick until there is one, then reads the key from the cards', () => {
    expect(render(PICK)).toContain('Choose an issue…');
    expect(render('AER-9')).toContain('AER-9 — Long closed epic');
  });
});

describe('BulkChange', () => {
  const statuses = [
    { id: 1, name: 'To Do', sortOrder: 1 },
    { id: 2, name: 'Done', sortOrder: 2 },
  ] as Status[];
  const projects = [
    { id: 1, key: 'AER', name: 'Aerie' },
    { id: 2, key: 'FIL', name: 'Filing' },
  ] as Project[];
  const card = (n: number): IssueCard =>
    ({ key: `AER-${n}`, title: `Issue ${n}`, type: 'task', statusId: 1, projectKey: 'AER', preApprovalOwn: 'none' }) as IssueCard;

  const renderProjects = (projectList: Project[], selected: IssueCard[], form = EMPTY_FORM): string =>
    renderToStaticMarkup(
      <BulkChange
        form={form}
        onForm={() => {}}
        selected={selected}
        statuses={statuses}
        projects={projectList}
        scopeIds={[]}
        candidates={selected}
        onApplied={() => {}}
        onClose={() => {}}
      />,
    );
  const render = (selected: IssueCard[], form = EMPTY_FORM): string => renderProjects(projects, selected, form);

  it('starts every field at leave alone, with nothing to apply', () => {
    const html = render([card(1)]);
    expect(html).toContain('Nothing to apply');
    expect(html).toContain('Stop bulk edit');
    expect(html.match(/— leave alone —/g)?.length).toBeGreaterThanOrEqual(3);
  });

  it('offers Priority, Pre-approval and Human work, each starting at leave alone, in the issue page\'s words', () => {
    const html = render([card(1)]);
    const selectFor = (label: string): string => {
      const match = html.match(new RegExp(`${label}</span>[\\s\\S]*?<select[\\s\\S]*?</select>`));
      expect(match, label).not.toBeNull();
      return match![0];
    };
    const words = (select: string): string[] => [...select.matchAll(/<option[^>]*>([^<]*)<\/option>/g)].map((m) => m[1]);
    expect(words(selectFor('Priority'))).toEqual([
      '— leave alone —',
      'Inherit',
      'Emergency',
      'Expedited',
      'Normal',
      'Low',
      'Economy',
      'Paused',
    ]);
    expect(words(selectFor('Pre-approval'))).toEqual(['— leave alone —', 'Inherit', 'None', 'Express', 'Pre-approved']);
    expect(words(selectFor('Human work'))).toEqual(['— leave alone —', 'Inherit', 'Human', 'Local', 'Agent']);
  });

  it('offers Category, starting at leave alone, with the issue page\'s three words', () => {
    const html = render([card(1)]);
    const match = html.match(/Category<\/span>[\s\S]*?<select[\s\S]*?<\/select>/);
    expect(match).not.toBeNull();
    const words = [...match![0].matchAll(/<option[^>]*>([^<]*)<\/option>/g)].map((m) => m[1]);
    expect(words).toEqual(['— leave alone —', 'Feature', 'Bug', 'None']);
    expect(match![0]).toContain(`value="${KEEP}"`);
    expect(render([card(1)], { ...EMPTY_FORM, category: 'bug' })).toContain('Apply to 1');
  });

  it('has something to apply once any one of the three is chosen', () => {
    expect(render([card(1)], { ...EMPTY_FORM, priority: 'paused' })).toContain('Apply to 1');
    expect(render([card(1)], { ...EMPTY_FORM, preApproval: 'inherit' })).toContain('Apply to 1');
    expect(render([card(1)], { ...EMPTY_FORM, humanWork: 'agent' })).toContain('Apply to 1');
    expect(render([card(1)])).toContain('Nothing to apply');
  });

  it('disables Pre-approved for a person who may not approve, with a title naming the ticked issue', () => {
    const html = renderProjects([{ ...projects[0], canApprove: false } as Project], [card(1)]);
    expect(html).toMatch(/<option[^>]*value="preapproved"[^>]*disabled=""[^>]*title="AER-1: Only an owner or approver/);
    expect(html).not.toMatch(/<option[^>]*value="express"[^>]*disabled/);
  });

  it('leaves Pre-approved open for an approver', () => {
    const html = renderProjects([{ ...projects[0], canApprove: true } as Project], [card(1)]);
    expect(html).not.toMatch(/<option[^>]*value="preapproved"[^>]*disabled/);
  });

  it('names the ticked issue under the field when the held choice is blocked', () => {
    const html = renderProjects([{ ...projects[0], canApprove: false } as Project], [card(1)], {
      ...EMPTY_FORM,
      preApproval: 'preapproved',
    });
    expect(html).toContain('AER-1: Only an owner or approver');
  });

  it('names the count on Apply once a change is chosen', () => {
    expect(render([card(1), card(2)], { ...EMPTY_FORM, type: 'bug' })).toContain('Apply to 2');
  });

  it('asks for ticks, and disables Apply, with nothing ticked', () => {
    const html = render([], { ...EMPTY_FORM, type: 'bug' });
    expect(html).toContain('Tick the issues to change.');
    expect(html).toMatch(/<button[^>]*disabled[^>]*>Apply</);
    expect(html).not.toContain('Apply to 0');
    expect(render([], EMPTY_FORM)).toContain('Nothing to apply');
    expect(render([card(1)], { ...EMPTY_FORM, type: 'bug' })).not.toContain('Tick the issues to change.');
  });

  it('says so, and disables Apply, past 500 ticked', () => {
    const many = Array.from({ length: 501 }, (_, n) => card(n + 1));
    const html = render(many, { ...EMPTY_FORM, type: 'bug' });
    expect(html).toContain('501 are ticked');
    expect(html).toContain('500 at most');
    expect(html).toMatch(/<button[^>]*disabled[^>]*>Apply to 501/);
    expect(render(many.slice(0, 500), { ...EMPTY_FORM, type: 'bug' })).not.toContain('500 at most');
  });
});

describe('BulkOutcome', () => {
  const result: IssueBulkResult = {
    changed: ['AER-1'],
    unchanged: ['AER-2'],
    failures: [{ key: 'AER-3', reason: 'column is full' }],
    rekeyed: [{ from: 'AER-4', to: 'FIL-7' }],
  } as IssueBulkResult;

  it('says what happened, each refusal and each new key', () => {
    const html = renderToStaticMarkup(<BulkOutcome result={result} inScope={() => true} />);
    expect(html).toContain('1 changed, 1 already like that, 1 refused, 1 moved to FIL');
    expect(html).toContain('column is full');
    expect(html).toContain('AER-4');
    expect(html).toContain('FIL-7');
    expect(html).not.toContain("Left this tab's scope");
  });

  it('names an issue that left the tab\'s scope', () => {
    const html = renderToStaticMarkup(<BulkOutcome result={result} inScope={(key) => key === 'AER'} />);
    expect(html).toContain("Left this tab&#x27;s scope");
    expect(html).toContain('FIL-7');
  });
});
