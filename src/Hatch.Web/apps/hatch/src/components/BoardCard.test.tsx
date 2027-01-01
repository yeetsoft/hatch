import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import type { ReactElement } from 'react';
import { DndContext } from '@dnd-kit/core';
import { SortableContext } from '@dnd-kit/sortable';
import { MemoryRouter } from 'react-router-dom';
import { BoardCard, CardPreview, lineClick } from './BoardCard';
import { TRAILS, STREAMING } from '../lib/tileMarks';
import { countWords, needsMe, stripLabel } from '../lib/storiesOnEpics';
import type { ContributionRecord, IssueCard, Project, Status } from '../types';

const card = (over: Partial<IssueCard> = {}): IssueCard => ({
  key: 'AER-1',
  projectKey: 'AER',
  type: 'task',
  title: 'A task',
  statusId: 1,
  rank: 0,
  parentKey: null,
  readyAt: null,
  dueAt: null,
  openQuestions: 0,
  assignee: null,
  claim: null,
  expedited: false,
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
  projectPriority: 'normal',
  ...over,
});

const readyState = { ready: true, startsAt: null, waitsOn: [], waitsOnFrom: null, waitsOnBeyondScope: false };
const blockedState = { ...readyState, ready: false, waitsOn: ['AER-12', 'AER-14'] };

const project = (over: Partial<Project> = {}): Project => ({
  id: 1,
  key: 'AER',
  name: 'Aerial',
  issueCount: 1,
  lastIssueNumber: 1,
  createdAt: '2026-01-01T00:00:00Z',
  color: '#336699',
  icon: null,
  logoUpdatedAt: null,
  repositories: [],
  members: [],
  canApprove: false,
  canAdminister: false,
  landing: 'pull-request',
  checksRequired: true,
  onePullRequest: false,
  autoHealBugEnabled: false,
  autoHealBugPriority: 'emergency',
  autoHealBugPreApproval: 'express',
  autoHealBugStatusId: null,
  autoHealBugModel: 'fable',
  autoHealBugEffort: 'max',
  repoSourced: false,
  repoSourcedBy: null,
  repoSourcedAt: null,
  bindsTracker: false,
  bindsTrackerBy: null,
  bindsTrackerAt: null,
  reflectionCadenceDays: null,
  reflectionLastPeriodStart: null,
  reflectionNextDueAt: null,
  storiesOnEpics: false,
  checkApprovesMerge: false,
  checkApprovesMergeBy: null,
  checkApprovesMergeAt: null,
  noCodeCloses: false,
  noCodeClosesBy: null,
  noCodeClosesAt: null,
  runnersWorkContributions: false,
  runnersWorkContributionsBy: null,
  runnersWorkContributionsAt: null,
  filesContributions: false,
  filesContributionsBy: null,
  filesContributionsAt: null,
  allowsUnsignedCommits: true,
  allowsUnsignedCommitsBy: null,
  allowsUnsignedCommitsAt: null,
  filesSecondTryTickets: true,
  filesSecondTryTicketsBy: null,
  filesSecondTryTicketsAt: null,
  keysPickModels: false,
  keysPickModelsBy: null,
  keysPickModelsAt: null,
  onePullRequestPolicy: 'optional',
  onePullRequestPolicyBy: null,
  onePullRequestPolicyAt: null,
  priority: 'normal',
  priorityBy: null,
  priorityAt: null,
  ...over,
});

const status = (id: number, sortOrder: number, opts: Partial<Status> = {}): Status => ({
  id,
  name: `status-${id}`,
  sortOrder,
  isTerminal: false,
  isDeferred: false,
  isWip: false,
  expressSkips: false,
  parentPulls: false,
  agentFiles: false,
  isImplementation: false,
  isProtected: false,
  mergesPullRequest: false,
  runnerTags: [],
  color: '#6b7280',
  ...opts,
});

const between = (html: string, open: string) => {
  const start = html.indexOf(open);
  expect(start).toBeGreaterThanOrEqual(0);
  const end = html.indexOf('</div>', start);
  return html.slice(start, end);
};

// useSortable needs a DndContext above it and the id in a SortableContext's
// own items to resolve without throwing - neither does any dragging here, so
// a static render never exercises sensors or a DragOverlay.
const renderSortable = (node: ReactElement, ids: string[]) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <DndContext>
        <SortableContext items={ids}>{node}</SortableContext>
      </DndContext>
    </MemoryRouter>,
  );

describe('BoardCard CardFace', () => {
  it('draws only the project mark and the key on the head, no type word and no enhancers', () => {
    const full = card({
      priority: 'expedited',
      express: true,
      dangerous: 'x',
      claim: { claimedBy: 'hatch', runner: 'Jeff Winger', claimedAt: new Date().toISOString(), heartbeatAt: new Date().toISOString(), chatter: null, chatterAt: null, ttlSeconds: 300, stallLapseSeconds: 600 },
      openQuestions: 2,
      held: true,
      assignee: { kind: 'person', id: '1', name: 'Ada' },
    });
    const html = renderToStaticMarkup(
      <CardPreview card={full} waiting={false} terminal={false} project={project()} />,
    );

    const head = between(html, '<div class="hatch-card-head">');
    expect(head).toContain('hatch-project-mark');
    expect(head).toContain('hatch-card-key');
    expect(head).not.toContain('hatch-card-expedited');
    expect(head).not.toContain('hatch-card-dangerous');
    expect(head).not.toContain('hatch-card-preapproved');
    expect(head).not.toContain('hatch-card-claim');
    expect(head).not.toContain('hatch-card-asking');
    expect(head).not.toContain('hatch-card-held');
    expect(head).not.toContain('hatch-card-assignee');
    expect(head).not.toContain('hatch-badge');

    // The type is a glyph on the card now, not a word anywhere on it - fixture's
    // default type is 'task'.
    expect(html).toContain('hatch-type-glyph--task');
    expect(html).not.toContain('>epic<');
    expect(html).not.toContain('>story<');
    expect(html).not.toContain('>task<');
    expect(html).not.toContain('>bug<');
  });

  const face = (over: Partial<IssueCard>) =>
    renderToStaticMarkup(<CardPreview card={card(over)} waiting={false} terminal={false} project={project()} />);
  const glyphOf = (html: string) => {
    const start = html.indexOf('<span class="hatch-type-glyph');
    expect(start).toBeGreaterThanOrEqual(0);
    return html.slice(start, html.indexOf('</span>', start));
  };
  const trailLines = (html: string) => (glyphOf(html).match(/hatch-type-tile-trail/g) ?? []).length;

  it.each([
    ['emergency', 'task; Emergency - the highest priority, first above everything expedited'],
    ['expedited', 'task; Expedited - this one goes first'],
    ['economy', 'task; Economy - worked only with usage that would otherwise go spare'],
  ] as const)('titles the tile with its type, then the %s sentence', (priority, title) => {
    expect(face({ priority })).toContain(`title="${title}" aria-label="${title}"`);
  });

  it('titles the tile with the express and the pre-approved sentences, one at a time', () => {
    const express = 'Express - carried past a column marked Express skips, with no session';
    const preapproved =
      'Pre-approved - the approve press given in advance: carried into the merge column, or closed, with no session';
    expect(face({ preApproval: 'express', express: true })).toContain(`title="task; ${express}"`);
    // Pre-approved carries the express flag too, and says its own sentence alone.
    const both = face({ preApproval: 'preapproved', express: true });
    expect(both).toContain(`title="task; ${preapproved}"`);
    expect(both).not.toContain('Express - carried');
    expect(face({ priority: 'emergency', preApproval: 'preapproved', express: true })).toContain(
      `title="task; Emergency - the highest priority, first above everything expedited; ${preapproved}"`,
    );
  });

  it('titles a bare tile with the type word alone, whatever low and paused say on the row', () => {
    for (const over of [{}, { priority: 'low' as const }, { priority: 'paused' as const }]) {
      expect(face(over)).toContain('title="task" aria-label="task"');
    }
  });

  it('draws the tile as the flame and the trail say, by level', () => {
    expect(glyphOf(face({ priority: 'emergency' }))).toContain('fill:var(--heat)');
    expect(glyphOf(face({ priority: 'expedited' }))).toContain('fill:var(--heat)');
    expect(glyphOf(face({ priority: 'economy' }))).not.toContain('fill:var(--heat)');
    expect(glyphOf(face({ priority: 'economy' }))).toContain('opacity="0.4"');
    expect(glyphOf(face({}))).not.toContain('fill:var(--heat)');
    // The trail reads the level, never the express flag.
    expect(trailLines(face({ preApproval: 'none', express: true }))).toBe(0);
    expect(glyphOf(face({ preApproval: 'express' }))).toContain(`d="${TRAILS.express.lines}"`);
    expect(glyphOf(face({ preApproval: 'preapproved' }))).toContain(`d="${TRAILS.preapproved.lines}"`);
    expect(glyphOf(face({ preApproval: 'preapproved' }))).toContain('hatch-type-tile-lean');
    expect(glyphOf(face({ priority: 'emergency', preApproval: 'preapproved' }))).toContain(
      `d="${STREAMING.lines}"`,
    );
  });

  it('draws the same tile on the board card as on the drag preview', () => {
    const dragged = card({ priority: 'emergency', preApproval: 'preapproved' });
    const sortable = renderSortable(<BoardCard card={dragged} />, [dragged.key]);
    expect(glyphOf(sortable)).toBe(glyphOf(face({ priority: 'emergency', preApproval: 'preapproved' })));
  });

  it('no longer draws the emergency, expedited, economy, express or pre-approved marks', () => {
    for (const over of [
      { priority: 'emergency' as const },
      { priority: 'expedited' as const },
      { priority: 'economy' as const },
      { preApproval: 'express' as const, express: true },
      { preApproval: 'preapproved' as const, express: true },
    ]) {
      const html = face(over);
      for (const glyph of ['🚨', '↑', '🌙', '»', '✓']) expect(html, glyph).not.toContain(glyph);
      expect(html).not.toContain('hatch-card-marks');
      expect(html).not.toContain('hatch-card-preapproved');
      expect(html).not.toContain('hatch-card-expedited');
    }
  });

  it('keeps ↓ for low and ⏸ for paused, and on a normal card in a paused project', () => {
    expect(between(face({ priority: 'low' }), '<div class="hatch-card-marks">')).toContain('↓');
    expect(between(face({ priority: 'paused' }), '<div class="hatch-card-marks">')).toContain('⏸');
    expect(between(face({ projectPriority: 'paused' }), '<div class="hatch-card-marks">')).toContain('⏸');
    expect(between(face({ projectPriority: 'low' }), '<div class="hatch-card-marks">')).toContain('↓');
  });

  it('keeps the other marks beside a tile that draws its level', () => {
    const html = face({ priority: 'emergency', preApproval: 'preapproved', express: true, dangerous: 'x' });
    const marks = between(html, '<div class="hatch-card-marks">');
    expect(marks).toContain('hatch-card-dangerous');
    expect(marks).not.toContain('hatch-card-expedited');
  });

  it('makes room for the trail: the contribution mark steps left and the head takes its padding', () => {
    const contribution: ContributionRecord = {
      pullRequestUrl: null,
      headBranch: null,
      authorLogin: 'someone',
      authorAssociation: 'NONE',
      filedAt: '2026-11-11T00:00:00Z',
      filedBy: 'runner',
    };
    const trailed = face({ preApproval: 'preapproved', contribution });
    expect(trailed).toContain('hatch-contribution-mark--card hatch-contribution-mark--trailed');
    expect(trailed).toContain('hatch-card-head hatch-card-head--trailed hatch-card-head--contribution');
    const plain = face({ contribution });
    expect(plain).not.toContain('hatch-contribution-mark--trailed');
    expect(plain).toContain('hatch-card-head hatch-card-head--contribution');
    expect(face({ preApproval: 'preapproved' })).toContain('hatch-card-head hatch-card-head--trailed"');
    expect(face({ priority: 'expedited' })).toContain('<div class="hatch-card-head">');
  });

  it('draws a muted passed-over mark for a level that was not honoured, titled with the sentence', () => {
    const html = renderToStaticMarkup(
      <CardPreview
        card={card({
          preApprovalPassedOver: 'OPS-1',
          preApprovalPassedOverLevel: 'preapproved',
          priorityPassedOver: 'OPS-1',
          priorityPassedOverLevel: 'expedited',
        })}
        waiting={false}
        terminal={false}
        project={project()}
      />,
    );

    const marks = between(html, '<div class="hatch-card-marks">');
    expect(marks).toContain('class="hatch-card-preapproved passedover" title="pre-approved on OPS-1, not honoured in AER"');
    expect(marks).toContain('class="hatch-card-expedited passedover" title="expedited on OPS-1, not honoured in AER"');
  });

  it('says outside your scope on a passed-over mark whose ancestor is masked', () => {
    const html = renderToStaticMarkup(
      <CardPreview
        card={card({ priorityPassedOverLevel: 'expedited', fromBeyondScope: ['priorityPassedOver'] })}
        waiting={false}
        terminal={false}
        project={project()}
      />,
    );

    expect(html).toContain('title="expedited from an issue outside your scope, not honoured in AER"');
  });

  it('titles an honoured mark with where it came from, else its fixed text', () => {
    const inherited = renderToStaticMarkup(
      <CardPreview
        card={card({ priority: 'expedited', priorityFrom: 'AER-0' })}
        waiting={false}
        terminal={false}
        project={project()}
      />,
    );
    expect(inherited).toContain('title="task; expedited on AER-0"');

    const own = renderToStaticMarkup(
      <CardPreview card={card({ priority: 'expedited' })} waiting={false} terminal={false} project={project()} />,
    );
    expect(own).toContain('title="task; Expedited - this one goes first"');
  });

  it('titles the parent row with the pull sentence', () => {
    const html = renderToStaticMarkup(
      <CardPreview
        card={card({ parentKey: 'OPS-1', pullPassedOver: 'OPS-1' })}
        waiting={false}
        terminal={false}
        project={null}
      />,
    );

    expect(html).toContain('title="OPS-1 is in progress, but its pull is not honoured in AER"');
  });

  it('wears the local-model mark at prefer and require, naming the ancestor, and none at none', () => {
    const draw = (over: Partial<IssueCard>) =>
      between(
        renderToStaticMarkup(
          <CardPreview card={card(over)} waiting={false} terminal={false} project={project()} />,
        ),
        '<div class="hatch-card-marks">',
      );

    const prefer = draw({ localModel: 'prefer', localModelFrom: 'HA-5' });
    expect(prefer).toContain('hatch-card-localmodel prefer');
    expect(prefer).toContain('title="Local model: prefer, inherited from HA-5"');
    const require = draw({ localModel: 'require', localModelOwn: 'require' });
    expect(require).toContain('hatch-card-localmodel require');
    expect(require).toContain('title="Local model: require"');
    expect(draw({ priority: 'low' })).not.toContain('hatch-card-localmodel');
  });

  it('wears the human-work mark when human, naming the ancestor, and not when agent', () => {
    const draw = (over: Partial<IssueCard>) =>
      between(
        renderToStaticMarkup(
          <CardPreview card={card(over)} waiting={false} terminal={false} project={project()} />,
        ),
        '<div class="hatch-card-marks">',
      );

    const inherited = draw({ humanWork: 'human', humanWorkFrom: 'HA-5', humanWorkState: readyState });
    expect(inherited).toContain('hatch-card-humanwork');
    expect(inherited).toContain(
      'title="Human work, ready - a person does this one now, and no runner picks it up, inherited from HA-5"',
    );
    const own = draw({ humanWork: 'human', humanWorkOwn: 'human', humanWorkState: readyState });
    expect(own).toContain('hatch-card-humanwork human');
    expect(own).not.toContain('blocked');
    expect(own).toContain('title="Human work, ready - a person does this one now, and no runner picks it up"');
    const blocked = draw({ humanWork: 'human', humanWorkState: blockedState });
    expect(blocked).toContain('hatch-card-humanwork human blocked');
    expect(blocked).toContain('◇');
    expect(blocked).not.toContain('◆');
    expect(blocked).toContain('title="Human work, blocked - waits on AER-12 and AER-14. No runner picks it up."');
    const settled = draw({ humanWork: 'human' });
    expect(settled).toContain('◆');
    expect(settled).not.toContain('blocked');
    expect(settled).toContain('title="Human work - a person does this one, and no runner picks it up"');
    expect(
      renderToStaticMarkup(
        <CardPreview card={card({ humanWork: 'agent' })} waiting={false} terminal={false} project={project()} />,
      ),
    ).not.toContain('hatch-card-humanwork');
  });

  it('wears the local mark when local, naming the ancestor, in a class apart from human', () => {
    const draw = (over: Partial<IssueCard>) =>
      between(
        renderToStaticMarkup(
          <CardPreview card={card(over)} waiting={false} terminal={false} project={project()} />,
        ),
        '<div class="hatch-card-marks">',
      );

    const own = draw({ humanWork: 'local', humanWorkOwn: 'local' });
    expect(own).toContain('hatch-card-humanwork local');
    expect(own).toContain('title="Local work - somebody is working this outside the runners, and no runner picks it up"');
    expect(own).toContain('⌂');
    expect(own).not.toContain('◆');
    const inherited = draw({ humanWork: 'local', humanWorkFrom: 'HA-5' });
    expect(inherited).toContain(
      'title="Local work - somebody is working this outside the runners, and no runner picks it up, inherited from HA-5"',
    );
    expect(draw({ humanWork: 'human' })).toContain('◆');
    expect(
      renderToStaticMarkup(
        <CardPreview card={card({ humanWork: 'agent' })} waiting={false} terminal={false} project={project()} />,
      ),
    ).not.toContain('hatch-card-humanwork');
  });

  it('wears the design mark when marked, with the sentence for its state, and not when unmarked or absent', () => {
    const draw = (over: Partial<IssueCard>) =>
      renderToStaticMarkup(
        <CardPreview card={card(over)} waiting={false} terminal={false} project={project()} />,
      );

    const daysAgo = (days: number) => new Date(Date.now() - days * 86_400_000).toISOString();

    const waiting = draw({ design: true, designedAt: daysAgo(3), designDoneAt: null });
    expect(waiting).toContain('hatch-card-design');
    expect(waiting).toContain('title="Marked for design 3 days ago"');

    const done = draw({ design: true, designedAt: daysAgo(3), designDoneAt: daysAgo(1) });
    expect(done).toContain('hatch-card-design');
    expect(done).toContain('title="Designed 1 day ago"');

    expect(draw({ design: false })).not.toContain('hatch-card-design');
    expect(draw({})).not.toContain('hatch-card-design');
  });

  it('wears the dangerous mark, with the reason in its title, when dangerous', () => {
    const dangerous = card({ dangerous: 'load-tests the API' });
    const html = renderToStaticMarkup(
      <CardPreview card={dangerous} waiting={false} terminal={false} project={project()} />,
    );

    const marks = between(html, '<div class="hatch-card-marks">');
    expect(marks).toContain('hatch-card-dangerous');
    expect(marks).toContain('title="Dangerous - load-tests the API"');
  });

  it('wears the no-code mark, with the reason in its title, when finished with no code', () => {
    const noCode = card({ noCode: 'the setting was already right' });
    const html = renderToStaticMarkup(
      <CardPreview card={noCode} waiting={false} terminal={false} project={project()} />,
    );

    const marks = between(html, '<div class="hatch-card-marks">');
    expect(marks).toContain('hatch-card-nocode');
    expect(marks).toContain('title="Finished with no code - the setting was already right"');
  });

  it('wears no no-code mark on a card that was not declared finished with no code', () => {
    const bare = card();
    const html = renderToStaticMarkup(
      <CardPreview card={bare} waiting={false} terminal={false} project={project()} />,
    );

    expect(html).not.toContain('hatch-card-nocode');
  });

  it('wears the no-code mark alone on the row when the card is also pre-approved', () => {
    const both = card({ preApproval: 'preapproved', express: true, noCode: 'the setting was already right' });
    const html = renderToStaticMarkup(
      <CardPreview card={both} waiting={false} terminal={false} project={project()} />,
    );

    const marks = between(html, '<div class="hatch-card-marks">');
    expect(marks).not.toContain('hatch-card-preapproved');
    expect(marks).toContain('hatch-card-nocode');
  });

  it('wears the pause mark for its paused project, with the project-paused title, even at normal priority', () => {
    const inAPausedProject = card({ priority: 'normal', projectPriority: 'paused' });
    const html = renderToStaticMarkup(
      <CardPreview card={inAPausedProject} waiting={false} terminal={false} project={project()} />,
    );

    const marks = between(html, '<div class="hatch-card-marks">');
    expect(marks).toContain('hatch-card-expedited paused');
    expect(marks).toContain(
      'title="Paused - its project is paused; a person set it aside and the loop leaves it where it stands"',
    );
  });

  it('draws the marks row for a card with nothing set but a paused project', () => {
    const inAPausedProject = card({ priority: 'normal', projectPriority: 'paused' });
    const html = renderToStaticMarkup(
      <CardPreview card={inAPausedProject} waiting={false} terminal={false} project={null} />,
    );

    expect(html).toContain('hatch-card-marks');
  });

  it('wears the low mark for its low project, with the project title, at normal priority', () => {
    const inALowProject = card({ priority: 'normal', projectPriority: 'low' });
    const html = renderToStaticMarkup(
      <CardPreview card={inALowProject} waiting={false} terminal={false} project={project()} />,
    );

    const marks = between(html, '<div class="hatch-card-marks">');
    expect(marks).toContain('hatch-card-expedited low');
    expect(marks).toContain('↓');
    expect(marks).toContain(
      'title="Low - its project is low priority; its tickets wait while another project has work"',
    );
  });

  it('keeps its own title for a low card in a low project', () => {
    const html = renderToStaticMarkup(
      <CardPreview
        card={card({ priority: 'low', projectPriority: 'low' })}
        waiting={false}
        terminal={false}
        project={project()}
      />,
    );

    const marks = between(html, '<div class="hatch-card-marks">');
    expect(marks).toContain('title="Low - reached after everything normal, and only while the session window is on pace"');
    expect(marks).not.toContain('its project is low priority');
  });

  it('draws neither the low mark nor the project title for an expedited card in a low project', () => {
    const html = renderToStaticMarkup(
      <CardPreview
        card={card({ priority: 'expedited', projectPriority: 'low' })}
        waiting={false}
        terminal={false}
        project={project()}
      />,
    );

    expect(html).not.toContain('↓');
    expect(html).not.toContain('its project is low priority');
  });

  it('draws the marks row for a card with nothing set but a low project', () => {
    const inALowProject = card({ priority: 'normal', projectPriority: 'low' });
    const html = renderToStaticMarkup(
      <CardPreview card={inALowProject} waiting={false} terminal={false} project={null} />,
    );

    expect(html).toContain('hatch-card-marks');
  });

  const trunkFix = [{ canonical: 'github.com/o/r', trunk: 'main', sha: 'abc', since: null, checks: ['api', 'CI'] }];

  it('wears the trunk-fix mark, naming the trunk and its failing checks, when a failing trunk names the issue', () => {
    const html = renderToStaticMarkup(
      <CardPreview card={card({ trunkFix })} waiting={false} terminal={false} project={project()} />,
    );

    const marks = between(html, '<div class="hatch-card-marks">');
    expect(marks).toContain('hatch-card-trunkfix');
    expect(marks).toContain('title="Fixes the trunk - main is failing (api, CI)"');
    expect(between(html, '<div class="hatch-card-head')).not.toContain('hatch-card-trunkfix');
  });

  it('draws the marks row for a card whose only mark is the trunk fix', () => {
    const html = renderToStaticMarkup(
      <CardPreview card={card({ trunkFix })} waiting={false} terminal={false} project={null} />,
    );

    expect(html).toContain('hatch-card-marks');
  });

  it.each([
    ['null', { trunkFix: null }],
    ['absent', {}],
    ['empty', { trunkFix: [] }],
  ])('wears no trunk-fix mark, and no marks row on a bare card, when trunkFix is %s', (_name, over) => {
    const html = renderToStaticMarkup(
      <CardPreview card={card(over)} waiting={false} terminal={false} project={null} />,
    );

    expect(html).not.toContain('hatch-card-trunkfix');
    expect(html).not.toContain('hatch-card-marks');
  });

  it('wears the trunk-fix mark beside an expedited priority', () => {
    const html = renderToStaticMarkup(
      <CardPreview
        card={card({ trunkFix, priority: 'emergency', expedited: true })}
        waiting={false}
        terminal={false}
        project={project()}
      />,
    );

    expect(between(html, '<div class="hatch-card-marks">')).toContain('hatch-card-trunkfix');
  });

  it('draws every enhancer together on the marks row, in order, ending in the assignee', () => {
    const full = card({
      priority: 'low',
      express: true,
      dangerous: 'load-tests the API',
      trunkFix,
      preApproval: 'preapproved',
      claim: { claimedBy: 'hatch', runner: 'Jeff Winger', claimedAt: new Date().toISOString(), heartbeatAt: new Date().toISOString(), chatter: null, chatterAt: null, ttlSeconds: 300, stallLapseSeconds: 600 },
      openQuestions: 2,
      held: true,
      assignee: { kind: 'person', id: '1', name: 'Ada' },
    });
    const html = renderToStaticMarkup(
      <CardPreview card={full} waiting={false} terminal={false} project={project()} />,
    );

    const marks = between(html, '<div class="hatch-card-marks">');
    const classes = [
      'hatch-card-expedited',
      'hatch-card-dangerous',
      'hatch-card-trunkfix',
      'hatch-card-claim',
      'hatch-card-asking',
      'hatch-card-held',
      'hatch-card-assignee',
    ];
    const indices = classes.map((c) => marks.indexOf(c));
    for (const i of indices) expect(i).toBeGreaterThanOrEqual(0);
    for (let i = 1; i < indices.length; i++) expect(indices[i]).toBeGreaterThan(indices[i - 1]);
    expect(indices[indices.length - 1]).toBe(marks.lastIndexOf('hatch-card-assignee'));
  });

  it('draws no marks row at all on a card with nothing to say', () => {
    const bare = card();
    const html = renderToStaticMarkup(
      <CardPreview card={bare} waiting={false} terminal={false} project={null} />,
    );

    expect(html).not.toContain('hatch-card-marks');
  });

  it('draws the parent chip from the card\'s own parentKey, with no parent card to look up', () => {
    const child = card({ parentKey: 'AER-999' });
    const html = renderToStaticMarkup(
      <CardPreview card={child} waiting={false} terminal={false} project={null} />,
    );

    // Asserted apart: the arrow and the key may be separate text nodes.
    expect(html).toContain('hatch-card-parent');
    expect(html).toContain('AER-999');
  });

  it('shows held and not stalled when both are set', () => {
    const both = card({ held: true, stalledAt: new Date().toISOString() });
    const html = renderToStaticMarkup(
      <CardPreview card={both} waiting={false} terminal={false} project={null} />,
    );

    expect(html).toContain('hatch-card-held');
    expect(html).not.toContain('hatch-card-stalled');
  });

  it('draws a dot per story, each coloured and titled from its own column, and the right "N of M done"', () => {
    const epic = card({ type: 'epic', key: 'AER-1' });
    const statuses = [
      status(1, 0, { color: '#111111' }),
      status(2, 1, { color: '#222222' }),
      status(3, 2, { color: '#333333', isTerminal: true }),
    ];
    const stories = [
      card({ key: 'AER-2', type: 'story', parentKey: 'AER-1', statusId: 1 }),
      card({ key: 'AER-3', type: 'story', parentKey: 'AER-1', statusId: 2 }),
      card({ key: 'AER-4', type: 'story', parentKey: 'AER-1', statusId: 3 }),
    ];
    const html = renderToStaticMarkup(
      <CardPreview card={epic} waiting={false} terminal={false} project={null} stories={stories} statuses={statuses} />,
    );

    expect(html.split('hatch-card-story-dot').length - 1).toBe(3);
    for (const [story, st] of [
      [stories[0], statuses[0]],
      [stories[1], statuses[1]],
      [stories[2], statuses[2]],
    ] as const) {
      const dotStart = html.indexOf(`title="${story.key} - ${st.name}"`);
      expect(dotStart).toBeGreaterThanOrEqual(0);
    }
    expect(html).toContain(countWords(3, 1));

    const strip = between(html, '<div class="hatch-card-stories"');
    expect(strip).toContain('aria-label="3 stories, 1 done"');
  });

  it('draws no stories strip when stories is absent or empty', () => {
    const bare = card();
    const noneHtml = renderToStaticMarkup(
      <CardPreview card={bare} waiting={false} terminal={false} project={null} />,
    );
    expect(noneHtml).not.toContain('hatch-card-stories');

    const emptyHtml = renderToStaticMarkup(
      <CardPreview card={bare} waiting={false} terminal={false} project={null} stories={[]} statuses={[]} />,
    );
    expect(emptyHtml).not.toContain('hatch-card-stories');
  });
});

// Every anchor's own span, start index inclusive and end index exclusive of
// its own `</a>` - used to check nothing is nested that should not be.
const anchorSpans = (html: string): Array<[number, number]> => {
  const spans: Array<[number, number]> = [];
  let from = 0;
  for (;;) {
    const start = html.indexOf('<a ', from);
    if (start < 0) break;
    const end = html.indexOf('</a>', start);
    expect(end).toBeGreaterThan(start);
    spans.push([start, end]);
    from = end + 4;
  }
  return spans;
};

describe('BoardCard, human work background', () => {
  // The class as a whole word, so hatch-card-humanwork (the mark) does not satisfy it.
  const classOf = (html: string, root: string): string[] =>
    (new RegExp(`class="(${root}[^"]*)"`).exec(html)?.[1] ?? '').split(' ');
  const board = (over: Partial<IssueCard>) =>
    classOf(renderSortable(<BoardCard card={card(over)} />, ['AER-1']), 'hatch-card');
  const preview = (over: Partial<IssueCard>) =>
    classOf(
      renderToStaticMarkup(
        <CardPreview card={card(over)} waiting={false} terminal={false} project={project()} />,
      ),
      'hatch-card hatch-card-preview',
    );

  it('wears the human class on ready work, on the card and on the drag preview, own or inherited', () => {
    for (const over of [
      { humanWork: 'human', humanWorkOwn: 'human', humanWorkState: readyState },
      { humanWork: 'human', humanWorkFrom: 'HA-5', humanWorkState: readyState },
    ] as Partial<IssueCard>[]) {
      expect(board(over)).toContain('human');
      expect(preview(over)).toContain('human');
    }
  });

  it('leaves blocked and settled human work plain', () => {
    for (const humanWorkState of [blockedState, null]) {
      expect(board({ humanWork: 'human', humanWorkState })).not.toContain('human');
      expect(preview({ humanWork: 'human', humanWorkState })).not.toContain('human');
    }
  });

  it('leaves a local, agent or inherit card plain', () => {
    for (const humanWork of ['local', 'agent', 'inherit'] as const) {
      expect(board({ humanWork })).not.toContain('human');
      expect(preview({ humanWork })).not.toContain('human');
    }
  });

  it('carries both asking and human on a human card that holds a question', () => {
    const classes = board({ humanWork: 'human', humanWorkState: readyState, openQuestions: 1 });

    expect(classes).toContain('asking');
    expect(classes).toContain('human');
  });
});

describe('BoardCard, awaiting human work', () => {
  const classOf = (html: string, root: string): string[] =>
    (new RegExp(`class="(${root}[^"]*)"`).exec(html)?.[1] ?? '').split(' ');
  const board = (over: Partial<IssueCard>, awaitsHuman?: boolean) =>
    classOf(renderSortable(<BoardCard card={card(over)} awaitsHuman={awaitsHuman} />, ['AER-1']), 'hatch-card');
  const preview = (over: Partial<IssueCard>, awaitsHuman?: boolean) =>
    classOf(
      renderToStaticMarkup(
        <CardPreview card={card(over)} waiting={false} terminal={false} project={project()} awaitsHuman={awaitsHuman} />,
      ),
      'hatch-card hatch-card-preview',
    );

  it('wears the awaits-human class on the card and on the drag preview', () => {
    expect(board({}, true)).toContain('awaits-human');
    expect(preview({}, true)).toContain('awaits-human');
  });

  it('is plain when it is false or absent', () => {
    for (const awaits of [false, undefined]) {
      expect(board({}, awaits)).not.toContain('awaits-human');
      expect(preview({}, awaits)).not.toContain('awaits-human');
    }
  });

  it('sits beside asking and human together', () => {
    const classes = board({ humanWork: 'human', humanWorkState: readyState, openQuestions: 1 }, true);

    expect(classes).toEqual(expect.arrayContaining(['asking', 'human', 'awaits-human']));
  });
});

describe('BoardCard, aged', () => {
  const age = {
    words: '14h 20m',
    title: 'In In Progress for 14h 20m. Normal here is under 6h (p90, last 30 days).',
  };
  const board = (over: Partial<IssueCard>, withAge: typeof age | null) =>
    renderSortable(<BoardCard card={card(over)} age={withAge} />, ['AER-1']);

  it('draws the chip with its words and its tooltip, and tints the card', () => {
    const html = board({}, age);

    expect(html).toContain('hatch-card-age');
    expect(html).toContain('14h 20m');
    expect(html).toContain(`title="${age.title}"`);
    expect(html).toMatch(/class="hatch-card[^"]* aged/);
    expect(html).toContain('hatch-card-marks');
  });

  it('draws the clock as a glyph hidden from a screen reader, the words doing the saying', () => {
    expect(board({}, age)).toMatch(/<svg[^>]*aria-hidden="true"/);
  });

  it('draws neither chip nor tint with no age', () => {
    for (const none of [null, undefined]) {
      const html = renderSortable(<BoardCard card={card()} age={none} />, ['AER-1']);

      expect(html).not.toContain('hatch-card-age');
      expect(html).not.toMatch(/class="hatch-card[^"]* aged/);
      expect(html).not.toContain('hatch-card-marks');
    }
  });

  it('keeps the asking wash and still shows the chip', () => {
    const html = board({ openQuestions: 1 }, age);

    expect(html).toMatch(/class="hatch-card[^"]* asking[^"]* aged|class="hatch-card[^"]* aged[^"]* asking/);
    expect(html).toContain('hatch-card-asking');
    expect(html).toContain('hatch-card-age');
  });

  it('is held tall enough under a flow band that the band cannot cover the chip', () => {
    const banded = renderSortable(
      <BoardCard card={card()} age={age} band={{ kind: 'clear', words: 'Clear' }} />,
      ['AER-1'],
    );

    expect(banded).toMatch(/class="hatch-card[^"]* aged[^"]* banded|class="hatch-card[^"]* banded[^"]* aged/);
    expect(board({}, age)).not.toContain('banded');
    expect(renderSortable(<BoardCard card={card()} band={{ kind: 'clear', words: 'Clear' }} />, ['AER-1'])).not.toMatch(
      /class="hatch-card[^"]* aged/,
    );
  });

  it('draws the chip after a stall mark and before the assignee', () => {
    const html = board({ stalledAt: '2026-11-22T00:00:00Z', assignee: { kind: 'person', id: '1', name: 'Ada' } }, age);

    expect(html.indexOf('hatch-card-stalled')).toBeLessThan(html.indexOf('hatch-card-age'));
    expect(html.indexOf('hatch-card-age')).toBeLessThan(html.indexOf('hatch-card-assignee'));
  });

  it('draws it on a card carrying stories, on the face', () => {
    const html = renderSortable(
      <BoardCard card={card({ type: 'epic' })} age={age} stories={[card({ key: 'AER-2', parentKey: 'AER-1', type: 'story' })]} statuses={[status(1, 0)]} />,
      ['AER-1'],
    );

    expect(html).toContain('hatch-card-age');
    expect(html).toMatch(/class="hatch-card[^"]* aged/);
  });

  it('tints the card under the cursor too', () => {
    const html = renderToStaticMarkup(<CardPreview card={card()} age={age} />);

    expect(html).toContain('hatch-card-preview');
    expect(html).toMatch(/class="hatch-card[^"]* aged/);
    expect(html).toContain('14h 20m');
  });
});

describe('BoardCard CardFace, a contribution', () => {
  const record: ContributionRecord = {
    pullRequestUrl: null,
    headBranch: null,
    authorLogin: 'someone',
    authorAssociation: 'NONE',
    filedAt: '2026-11-11T00:00:00Z',
    filedBy: 'runner',
    originKey: 'HA-9',
    originInstance: 'https://hatch.example.org',
  };
  const face = (c: IssueCard) =>
    renderToStaticMarkup(<CardPreview card={c} waiting={false} terminal={false} project={project()} />);

  it('wears nothing new without a record', () => {
    const html = face(card());
    expect(html).not.toContain('hatch-contribution');
  });

  it('wears the mark beside the type glyph, on every type, and names the origin', () => {
    for (const type of ['epic', 'reflection', 'story', 'task', 'bug'] as const) {
      const html = face(card({ type, contribution: record }));
      expect(html).toContain(`hatch-type-glyph--${type}`);
      expect(html).toContain('hatch-contribution-mark');
      expect(html).toContain('HA-9');
      expect(html).toContain('hatch.example.org');
    }
  });

  it('names @login where the record has no origin key', () => {
    const html = face(card({ contribution: { ...record, originKey: null, originInstance: null } }));
    expect(html).toContain('@someone');
  });

  it('nests no <a inside the face anchor', () => {
    const c = card({ contribution: record });
    const html = renderSortable(<BoardCard card={c} />, [c.key]);
    for (const [start, end] of anchorSpans(html)) {
      expect(html.slice(start, end).indexOf('<a ', 1)).toBe(-1);
    }
  });
});

describe('BoardCard, carrying stories', () => {
  const epic = card({ type: 'epic', key: 'AER-1' });
  const statuses = [
    status(1, 0, { name: 'Backlog', color: '#111111' }),
    status(2, 1, { name: 'Doing', color: '#222222' }),
    status(3, 2, { name: 'Done', color: '#333333', isTerminal: true }),
  ];
  const stories = [
    card({ key: 'AER-2', type: 'story', parentKey: 'AER-1', statusId: 1, title: 'First story' }),
    card({ key: 'AER-3', type: 'story', parentKey: 'AER-1', statusId: 2, title: 'Second story' }),
    card({ key: 'AER-4', type: 'story', parentKey: 'AER-1', statusId: 3, title: 'Third story' }),
  ];

  it('says tickets in the strip where a work ticket is carried', () => {
    const work = card({ key: 'AER-5', type: 'work', parentKey: 'AER-1', statusId: 1, title: 'A work ticket' });
    const html = renderSortable(<BoardCard card={epic} stories={[...stories, work]} statuses={statuses} />, [epic.key]);

    expect(html).toContain('aria-label="4 tickets, 1 done"');
  });

  it('draws one line per story, in order, each with its own column name', () => {
    const html = renderSortable(<BoardCard card={epic} stories={stories} statuses={statuses} />, [epic.key]);

    expect(html.split('class="hatch-card-story-line"').length - 1).toBe(stories.length);
    const indices = stories.map((s) => html.indexOf(`>${s.title}<`));
    for (const i of indices) expect(i).toBeGreaterThanOrEqual(0);
    for (let i = 1; i < indices.length; i++) expect(indices[i]).toBeGreaterThan(indices[i - 1]);

    for (const [story, st] of [
      [stories[0], statuses[0]],
      [stories[1], statuses[1]],
      [stories[2], statuses[2]],
    ] as const) {
      expect(html).toContain(`title="${story.key} - ${st.name}"`);
      expect(html).toContain(`>${st.name}<`);
    }
  });

  it('cuts a 300-character title with the ellipsis character truncate() appends', () => {
    const longTitle = 'x'.repeat(300);
    const longStory = card({ key: 'AER-5', type: 'story', parentKey: 'AER-1', statusId: 1, title: longTitle });
    const html = renderSortable(
      <BoardCard card={epic} stories={[longStory]} statuses={statuses} />,
      [epic.key],
    );

    expect(html).not.toContain(longTitle);
    expect(html).toContain('…');
    expect(html).not.toContain('...');
  });

  it('renders the toggle collapsed, with no story lines', () => {
    const html = renderSortable(
      <BoardCard card={epic} stories={stories} statuses={statuses} collapsed />,
      [epic.key],
    );

    const buttonStart = html.indexOf('<button');
    expect(buttonStart).toBeGreaterThanOrEqual(0);
    expect(html.slice(buttonStart, html.indexOf('</button>'))).toContain('aria-expanded="false"');
    expect(html).not.toContain('hatch-card-story-lines');
  });

  it('renders the toggle expanded, with the story lines, by default', () => {
    const html = renderSortable(<BoardCard card={epic} stories={stories} statuses={statuses} />, [epic.key]);

    const buttonStart = html.indexOf('<button');
    expect(buttonStart).toBeGreaterThanOrEqual(0);
    expect(html.slice(buttonStart, html.indexOf('</button>'))).toContain('aria-expanded="true"');
    expect(html).toContain('hatch-card-story-lines');
  });

  describe.each([
    ['an open question', { openQuestions: 1 }],
    ['a hold', { held: true }],
  ])('a story with %s', (_name, over) => {
    const needing = [stories[0], card({ ...stories[1], ...over }), stories[2]];

    it('draws its dot and icon as a "!" mark and its line as Needs me', () => {
      expect(needsMe(needing[1])).toBe(true);
      const html = renderSortable(<BoardCard card={epic} stories={needing} statuses={statuses} />, [epic.key]);

      expect(html.split('hatch-card-story-dot--needs-me').length - 1).toBe(1);
      expect(html.split('hatch-card-story-icon--needs-me').length - 1).toBe(1);
      expect(html.split('hatch-card-story-column--needs-me').length - 1).toBe(1);
      expect(html).toContain('>Needs me<');
      expect(html).toContain('title="AER-3 - Doing - needs me"');
      expect(html).toContain(`· 1 needs me`);
      expect(html).toContain(`aria-label="${stripLabel(3, 1, 1)}"`);
expect(html).toContain(`title="${stripLabel(3, 1, 1)}"`);
      expect(html).toContain('aria-label="3 stories, 1 done, 1 needs you"');
    });

    it('leaves the other stories as they were', () => {
      const html = renderSortable(<BoardCard card={epic} stories={needing} statuses={statuses} />, [epic.key]);

      expect(html).toContain('title="AER-2 - Backlog"');
      expect(html).toContain('title="AER-4 - Done"');
      expect(html).toContain('>Backlog<');
      expect(html).toContain('>Done<');
      expect(html).not.toContain('>Doing<');
    });

    it('keeps the dot and the count when collapsed, with no lines', () => {
      const html = renderSortable(
        <BoardCard card={epic} stories={needing} statuses={statuses} collapsed />,
        [epic.key],
      );

      expect(html).toContain('hatch-card-story-dot--needs-me');
      expect(html).toContain('· 1 needs me');
      expect(html).not.toContain('hatch-card-story-lines');
    });
  });

  describe('with stories left out of a limited read', () => {
    it('counts them as done, on the strip and in its label', () => {
      const html = renderSortable(
        <BoardCard card={epic} stories={stories} statuses={statuses} trimmed={5} />,
        [epic.key],
      );

      expect(html).toContain('6 of 8 done');
      expect(html).toContain(`aria-label="${stripLabel(8, 6)}"`);
      expect(html.split('hatch-card-story-dot').length - 1).toBe(stories.length);
      expect(html.split('class="hatch-card-story-line"').length - 1).toBe(stories.length);
    });

    it('still draws the strip, with no dot and no line, when every story was left out', () => {
      const html = renderSortable(
        <BoardCard card={epic} stories={[]} statuses={statuses} trimmed={4} />,
        [epic.key],
      );

      expect(html).toContain('hatch-card-stories');
      expect(html).toContain('4 of 4 done');
      expect(html).not.toContain('hatch-card-story-dot');
      expect(html).not.toContain('class="hatch-card-story-line"');
    });

    it('draws the count on the drag preview too', () => {
      const html = renderToStaticMarkup(
        <CardPreview card={epic} stories={[]} statuses={statuses} trimmed={2} />,
      );

      expect(html).toContain('2 of 2 done');
    });

    it('draws a plain card when nothing was left out', () => {
      const html = renderSortable(<BoardCard card={epic} stories={[]} statuses={statuses} trimmed={0} />, [epic.key]);

      expect(html).not.toContain('hatch-card-stories');
    });
  });

  it('marks nothing when no story is waiting on anyone', () => {
    const html = renderSortable(<BoardCard card={epic} stories={stories} statuses={statuses} />, [epic.key]);

    expect(html).not.toContain('needs-me');
    expect(html).not.toContain('Needs me');
    expect(html).not.toContain('needs you');
    expect(html).toContain('aria-label="3 stories, 1 done"');
  });

  it('nests no <a inside the face anchor, and no <button inside any <a', () => {
    const html = renderSortable(<BoardCard card={epic} stories={stories} statuses={statuses} />, [epic.key]);

    const spans = anchorSpans(html);
    expect(spans.length).toBeGreaterThan(0);
    for (const [start, end] of spans) {
      const inner = html.slice(start, end);
      expect(inner.indexOf('<a ', 1)).toBe(-1);
      expect(inner).not.toContain('<button');
    }
  });

  it('carries no hatch-card--carrying on a plain card or a stories-less epic', () => {
    const plainCard = card({ key: 'AER-9' });
    const plain = renderSortable(<BoardCard card={plainCard} />, [plainCard.key]);
    expect(plain).not.toContain('hatch-card--carrying');

    const bareEpic = renderSortable(<BoardCard card={epic} stories={[]} statuses={statuses} />, [epic.key]);
    expect(bareEpic).not.toContain('hatch-card--carrying');
  });
});

describe('lineClick', () => {
  const story = card({ key: 'AER-2', type: 'story', parentKey: 'AER-1' });

  it('calls onPeek with the story and prevents default on a plain click', () => {
    const onPeek = vi.fn();
    const preventDefault = vi.fn();
    lineClick(story, onPeek)({ button: 0, preventDefault });

    expect(onPeek).toHaveBeenCalledWith(story);
    expect(preventDefault).toHaveBeenCalled();
  });

  it('does neither on a ctrl-click', () => {
    const onPeek = vi.fn();
    const preventDefault = vi.fn();
    lineClick(story, onPeek)({ button: 0, ctrlKey: true, preventDefault });

    expect(onPeek).not.toHaveBeenCalled();
    expect(preventDefault).not.toHaveBeenCalled();
  });

  it('does neither with no onPeek', () => {
    const preventDefault = vi.fn();
    lineClick(story, undefined)({ button: 0, preventDefault });

    expect(preventDefault).not.toHaveBeenCalled();
  });
});

describe('BoardCard, fixed', () => {
  const draw = (fixed: boolean) =>
    renderToStaticMarkup(
      <MemoryRouter>
        <DndContext>
          <BoardCard card={card()} fixed={fixed} />
        </DndContext>
      </MemoryRouter>,
    );

  it('is a plain link: nothing says it can be lifted', () => {
    const html = draw(true);
    expect(html).toContain('href="/issues/AER-1"');
    expect(html).not.toContain('aria-roledescription');
    expect(html).not.toContain('role="button"');
    expect(html).not.toContain('aria-describedby');
  });

  it('is otherwise the card a column draws', () => {
    expect(draw(false)).toContain('aria-roledescription="sortable"');
  });
});

describe('BoardCard, parked', () => {
  const since = new Date(Date.now() - 12 * 86_400_000).toISOString();
  const parked = { pause: 'own' as const, from: null, since, by: 'Cass Nebula' };
  const age = { words: '14h 20m', title: 'In In Progress for 14h 20m.' };
  const board = (over: Partial<IssueCard>, withAge: typeof age | null = null) =>
    renderSortable(<BoardCard card={card({ parked, ...over })} age={withAge} />, ['AER-1']);
  const marks = (html: string) => between(html, '<div class="hatch-card-marks">');

  it('draws the mark first in the marks row, worded for its own pause, with the sentence as its title', () => {
    const row = marks(board({ priority: 'paused', claim: null }));

    expect(row.indexOf('hatch-card-parked')).toBeLessThan(row.indexOf('<span', row.indexOf('hatch-card-parked') + 1) + 1);
    expect(row).toMatch(/<span class="hatch-card-parked" title="Parked 12 days ago by Cass Nebula" tabindex="0">/);
    expect(row).toContain('12d');
    expect(row.match(/⏸/g)).toHaveLength(1);
  });

  it('draws it before the priority marks, and keeps a low mark', () => {
    const row = marks(board({ priority: 'low' }));

    expect(row.indexOf('hatch-card-parked')).toBeLessThan(row.indexOf('hatch-card-expedited low'));
  });

  it('words an ancestor with its key, and a hidden one with no key', () => {
    expect(marks(board({ parked: { pause: 'ancestor', from: 'AER-12', since, by: null } }))).toContain('with AER-12');

    const hidden = marks(board({ parked: { pause: 'ancestor', from: null, since, by: null } }));
    expect(hidden).toContain('with a ticket above it');
    expect(hidden).not.toMatch(/[A-Z]+-\d+/);
    expect(hidden).not.toContain(' by ');
  });

  it('words a project pause', () => {
    expect(marks(board({ parked: { pause: 'project', from: null, since, by: null } }))).toContain('with its project');
  });

  it('wears no age chip and no aged tint', () => {
    const html = board({}, age);

    expect(html).not.toContain('hatch-card-age');
    expect(html).not.toMatch(/class="hatch-card[^"]* aged/);
  });

  it('draws a due date as a date and never as late', () => {
    const html = board({ dueAt: '2020-01-01T00:00:00Z' });

    expect(html).toContain('hatch-chip');
    expect(html).not.toContain('hatch-chip-overdue');
    expect(html).toContain('hatch-chip-later');
  });

  it('keeps the ? mark and is not tinted as asking', () => {
    const html = board({ openQuestions: 1 });

    expect(html).toContain('hatch-card-asking');
    expect(html).not.toMatch(/class="hatch-card[^"]* asking/);
  });

  it('keeps the runner mark of a claim', () => {
    const html = board({
      claim: { claimedBy: 'hatch', runner: 'Jeff Winger', claimedAt: since, heartbeatAt: since, chatter: null, chatterAt: null, ttlSeconds: 300, stallLapseSeconds: 600 },
    });

    expect(html).toContain('Jeff Winger');
    expect(html).toContain('hatch-card-parked');
  });

  it('draws a card with no parked as it always was: the bare glyph and its age', () => {
    const html = board({ parked: null, priority: 'paused' }, age);

    expect(html).not.toContain('hatch-card-parked');
    expect(marks(html)).toContain('hatch-card-expedited paused');
    expect(html).toContain('hatch-card-age');
  });

  it('draws the card under the cursor bare: faint, with the glyph and none of the words', () => {
    const html = renderToStaticMarkup(<CardPreview card={card({ parked, priority: 'paused' })} />);

    expect(html).not.toContain('hatch-card-parked');
    expect(html).toContain('hatch-card-expedited paused');
    expect(html).toContain('paused');
  });
});

describe('BoardCard, marked to be split', () => {
  const marked = { splitAskedAt: new Date().toISOString(), splitAskedQuestion: 'Which terms?' };
  const board = (over: Partial<IssueCard>) => renderSortable(<BoardCard card={card(over)} />, ['AER-1']);

  it('has a short mark with the first sentence on hover and focus', () => {
    expect(board(marked)).toMatch(/<span class="hatch-card-split-asked" title="Waiting to be split at: Which terms\?" tabindex="0">/);
  });

  it('has none where it is not marked', () => {
    expect(board({})).not.toContain('hatch-card-split-asked');
  });
});
