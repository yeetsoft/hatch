import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import type { ReactNode } from 'react';
import { AssistantComposer } from '../components/AssistantComposer';
import { AssistantList } from '../components/AssistantList';
import { AssistantRunnerCard, WALL_OFF_NOTE } from '../components/AssistantRunnerCard';
import { AssistantThread, RunnerPicker, type ThreadContext } from '../components/AssistantThread';
import { turnsOf } from '../lib/conversationLines';
import type { Conversation, ConversationEvent, ConversationRunner, Utilization } from '../types';
import { AssistantPage, NoRunner } from './AssistantPage';

// The client reaches lib/clientLogger, which reads `window` at import, and
// there is no jsdom here. The sanitiser needs a DOM for the same reason.
vi.mock('../lib/clientLogger', () => ({ clientLogger: { error: () => {} } }));
vi.mock('../lib/markdown', () => ({ renderMarkdown: (source: string) => `<p>${source}</p>` }));

const NOW = new Date('2026-03-01T12:00:00Z');
const noop = () => {};

const draw = (node: ReactNode) => renderToStaticMarkup(<MemoryRouter>{node}</MemoryRouter>);

const row = (id: string, over: Partial<Conversation> = {}): Conversation => ({
  id,
  runner: 'Nimbus',
  state: 'idle',
  stopRequested: false,
  tokens: 0,
  cost: 0,
  createdAt: '2026-03-01T11:00:00Z',
  updatedAt: '2026-03-01T11:00:00Z',
  events: null,
  title: 'Why has it not moved',
  runnerState: 'idle',
  runnerClaimKey: null,
  machine: null,
  agent: null,
  unseen: false,
  ...over,
});

const line = (id: number, kind: ConversationEvent['kind'], body: string): ConversationEvent => ({
  id,
  turnId: 't',
  kind,
  body,
  at: '2026-03-01T11:59:5' + Math.min(id, 9) + 'Z',
});

const context = (state: ThreadContext['state']): ThreadContext => ({
  state,
  runner: 'Nimbus',
  runnerState: 'idle',
  now: NOW,
  projectKeys: ['DEMO'],
  issueHref: (key) => `/issues/${key}`,
  onIssue: noop,
});

const thread = (events: ConversationEvent[], state: ThreadContext['state'], over = {}) =>
  draw(
    <AssistantThread title="A title" turns={turnsOf(events, state)} pending={null} context={context(state)} {...over} />,
  );

describe('the list', () => {
  it('names each conversation, its runner and that runner’s state, and marks the open one', () => {
    const html = draw(
      <AssistantList
        now={NOW}
        currentId="a"
        conversations={[row('a'), row('b', { title: '', runner: 'Quark', runnerState: 'off' })]}
      />,
    );
    expect(html).toContain('href="/assistant/a"');
    expect(html).toContain('aria-current="page"');
    expect(html).toContain('Why has it not moved');
    expect(html).toContain('New conversation');
    expect(html).toContain('Nimbus · 1 hour ago');
    expect(html).toContain('aria-label="Quark is off"');
    expect(html).toContain('data-state="gone"');
  });

  it('says when there are none', () => {
    expect(draw(<AssistantList now={NOW} conversations={[]} />)).toContain('No conversations yet.');
  });
});

describe('the thread', () => {
  it('is a log that announces politely', () => {
    expect(thread([], 'idle')).toContain('role="log" aria-live="polite"');
  });

  it('shows the working line while a turn is open, with no fold', () => {
    const html = thread([line(1, 'user', 'Why?'), line(2, 'activity', 'Reading the board')], 'running');
    expect(html).toContain('Reading the board');
    expect(html).not.toContain('ran 1 command');
  });

  it('shows a sent message before the board has it', () => {
    expect(thread([], 'queued', { pending: 'Are you there?' })).toContain('Are you there?');
  });

  it('folds what was run, links known keys, and marks an ended turn', () => {
    const html = thread(
      [line(1, 'user', 'Why?'), line(2, 'activity', 'Reading the board'), line(3, 'text', 'DEMO-12 waits. UTF-8')],
      'idle',
    );
    expect(html).toContain('ran 1 command · 2 s');
    expect(html).toContain('aria-expanded="false"');
    expect(html).not.toContain('Reading the board');
    expect(html).toContain('<a href="/issues/DEMO-12" data-issue-key="DEMO-12">DEMO-12</a>');
    expect(html).not.toContain('data-issue-key="UTF-8"');

    expect(thread([line(1, 'user', 'Why?'), line(2, 'stopped', 'stopped')], 'idle')).toContain('Stopped.');
    expect(thread([line(1, 'user', 'Why?'), line(2, 'error', 'the runner stopped answering')], 'idle')).toContain(
      'the runner stopped answering',
    );
  });

  it('offers a way back on a phone, rename and delete for a real conversation', () => {
    const html = thread([], 'idle', { back: true, onRename: async () => {}, onDelete: noop });
    expect(html).toContain('href="/assistant"');
    expect(html).toContain('title="Rename"');
    expect(html).toContain('aria-label="Conversation actions"');
    expect(thread([], 'idle')).not.toContain('Conversation actions');
  });
});

describe('the runner picker', () => {
  const choice = (name: string, over: Partial<ConversationRunner> = {}): ConversationRunner => ({
    name,
    state: 'idle',
    where: null,
    agent: null,
    claimKey: null,
    why: null,
    ...over,
  });

  it('is a chip with one runner and a menu with several', () => {
    const one = choice('Nimbus');
    expect(draw(<RunnerPicker runners={[one]} picked={one} onPick={noop} />)).not.toContain('<button');

    const several = draw(
      <RunnerPicker
        runners={[one, choice('Quark', { state: 'off', why: 'switched off on this machine' })]}
        picked={one}
        onPick={noop}
      />,
    );
    expect(several).toContain('aria-label="Runner: Nimbus"');
    expect(several).toContain('switched off on this machine');
  });
});

describe('the composer', () => {
  const composer = (over = {}) =>
    draw(<AssistantComposer value="hi" placeholder="Message Nimbus…" hint="Reads only, beside the loop." onChange={noop} onSend={noop} {...over} />);

  it('offers Send, with the hints', () => {
    const html = composer();
    expect(html).toContain('>Send</button>');
    expect(html).toContain('Reads only, beside the loop.');
    expect(html).toContain('Enter sends');
    expect(composer({ value: '  ' })).toContain('disabled=""');
  });

  it('puts Stop in Send’s place while a turn runs', () => {
    const html = composer({ running: true });
    expect(html).toContain('>Stop</button>');
    expect(html).not.toContain('>Send</button>');
  });

  it('shows the board’s words for a refusal and keeps the draft', () => {
    const html = composer({ error: 'a turn is running' });
    expect(html).toContain('role="alert"');
    expect(html).toContain('a turn is running');
    expect(html).toContain('>hi</textarea>');
  });
});

describe('the runner column', () => {
  const usage = { limits: [{ window: 'session', label: 'Session', percent: 42, resetsAt: null }] } as unknown as Utilization;
  const card = (wallOff: boolean) =>
    draw(
      <AssistantRunnerCard
        now={NOW}
        wallOff={wallOff}
        usage={usage}
        runner={{ name: 'Nimbus', state: 'working', claimKey: 'DEMO-18', machine: 'galley', agent: 'claude', why: null }}
        totals={{ turns: 2, tokens: 38400, cost: 0.41, createdAt: '2026-03-01T11:00:00Z' }}
      />,
    );

  it('lists the tickets touched in the same column, and draws no block where there are none', () => {
    const touched = [{ issueKey: 'DEMO-9', type: 'task', title: 'Nine', verb: 'Moved' }];
    const html = draw(
      <AssistantRunnerCard now={NOW} wallOff={false} usage={null} runner={null} totals={null} touched={touched} />,
    );

    expect(html).toContain('Tickets it touched');
    expect(html).toContain('href="/issues/DEMO-9"');
    expect(html.indexOf('<aside')).toBeLessThan(html.indexOf('Tickets it touched'));
    expect(card(false)).not.toContain('Tickets it touched');
  });

  it('shows the runner, its machine and state, usage and cost', () => {
    const html = card(false);
    for (const words of ['Nimbus', 'href="/issues/DEMO-18"', 'galley', 'claude', '42%', (38400).toLocaleString(), '$0.41']) {
      expect(html).toContain(words);
    }
    expect(html).not.toContain(WALL_OFF_NOTE);
  });

  it('says who can talk to a runner with the wall off', () => {
    expect(card(true)).toContain(WALL_OFF_NOTE);
  });
});

describe('a person with no runner', () => {
  it('is told so and sent to get one', () => {
    const html = draw(<NoRunner />);
    expect(html).toContain('You have no runner yet');
    expect(html).toContain('href="/runner"');
    expect(html).toContain('Get the runner');
  });
});

describe('the page, asked about an issue', () => {
  const page = (state?: Record<string, unknown>) =>
    renderToStaticMarkup(
      <MemoryRouter initialEntries={[{ pathname: '/assistant', state }]}>
        <Routes>
          <Route path="/assistant" element={<AssistantPage />} />
        </Routes>
      </MemoryRouter>,
    );

  it('offers Ask about the issue the console sent it', () => {
    expect(page({ hatchAskAbout: 'DEMO-12' })).toContain('Ask about DEMO-12');
  });

  it('offers nothing without it', () => {
    expect(page()).not.toContain('Ask about DEMO');
    expect(page({ somethingElse: 'DEMO-12' })).not.toContain('Ask about DEMO');
  });
});
