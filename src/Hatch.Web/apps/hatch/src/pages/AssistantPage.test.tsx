import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import type { ReactNode } from 'react';
import { AssistantComposer } from '../components/AssistantComposer';
import { AssistantList } from '../components/AssistantList';
import { AssistantNotice } from '../components/AssistantNotice';
import { AssistantRunnerCard, WALL_OFF_NOTE } from '../components/AssistantRunnerCard';
import { OfferCard, TakeoverBand, WaitingLine } from '../components/AssistantTakeover';
import { AssistantThread, RunnerPicker, type ThreadContext } from '../components/AssistantThread';
import { pickNotice } from '../lib/assistantState';
import type { TakeoverView } from '../lib/assistantTakeover';
import { marksOf, turnsOf } from '../lib/conversationLines';
import type { Conversation, ConversationEvent, ConversationRunner, Utilization } from '../types';
import { NoRunner } from '../components/NoRunner';
import { AssistantPage } from './AssistantPage';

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
  runnerFacts: null,
  cutOff: false,
  takeover: null,
  hostClaimKey: null,
  hostClaimedAt: null,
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
    lastSeenAt: null,
    live: true,
    paused: false,
    exhaustedUntil: null,
    agentDownKind: null,
    revoked: false,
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

describe('taking a runner over', () => {
  const view = (over: Partial<TakeoverView> = {}): TakeoverView => ({
    kind: 'offer',
    key: 'DEMO-18',
    minutes: 14,
    when: null,
    ...over,
  });
  const offer = (over: Partial<TakeoverView> = {}, error: string | null = null) =>
    draw(<OfferCard runner="Nimbus" view={view(over)} error={error} onTake={noop} onDismiss={noop} />);
  const waiting = (over: Partial<TakeoverView>) =>
    draw(<WaitingLine runner="Nimbus" view={view({ kind: 'waiting', ...over })} onNow={noop} onCancel={noop} />);

  it('offers after the ticket or now, and says what each does', () => {
    const html = offer();
    for (const words of ['Take over Nimbus?', 'Nimbus is working DEMO-18, 14 minutes so far.', '>After DEMO-18</button>', '>Now</button>', '>Not now</button>', 'sets it aside']) {
      expect(html).toContain(words);
    }
  });

  it('offers only Take over and Not now where the runner is idle, with the board’s refusal', () => {
    const html = offer({ key: null }, 'Nimbus offers no conversations.');
    expect(html).toContain('>Take over</button>');
    expect(html).toContain('>Not now</button>');
    expect(html).not.toContain('>Now</button>');
    expect(html).toContain('role="alert"');
    expect(html).toContain('Nimbus offers no conversations.');
  });

  it('says what it waits on, with the ways out', () => {
    const after = waiting({ when: 'after' });
    expect(after).toContain('Waiting for DEMO-18 to finish on Nimbus, 14 minutes so far');
    expect(after).toContain('>Take over now</button>');
    expect(after).toContain('>Cancel</button>');

    const now = waiting({ when: 'now' });
    expect(now).toContain('Setting DEMO-18 aside on Nimbus');
    expect(now).not.toContain('Take over now');

    const idle = waiting({ when: 'after', key: null });
    expect(idle).toContain('Waiting for Nimbus to stand down');
    expect(idle).not.toContain('Take over now');
  });

  it('bands a held runner with Give back, and none while it goes back', () => {
    const held = draw(<TakeoverBand runner="Nimbus" onGive={noop} />);
    expect(held).toContain('<strong>Nimbus is yours.</strong> Its loop is stopped.');
    expect(held).toContain('every repository Nimbus serves.');
    expect(held).toContain('>Give back</button>');

    const returning = draw(<TakeoverBand runner="Nimbus" returning onGive={noop} />);
    expect(returning).toContain('Giving Nimbus back');
    expect(returning).not.toContain('<button');
  });

  it('draws the band over the log, the card under the turns, and each mark where it happened', () => {
    const events = [
      { ...line(1, 'takeover', 'Took over'), turnId: 'none' },
      line(2, 'user', 'Fix it'),
      { ...line(3, 'returned', 'Given back.\n- cafe: stashed'), turnId: 'none' },
    ];
    const html = thread(events, 'idle', { marks: marksOf(events), band: <p>THE BAND</p>, takeover: <p>THE CARD</p> });
    const at = (words: string) => html.indexOf(words);

    expect(at('THE BAND')).toBeLessThan(at('role="log"'));
    expect(at('Took over')).toBeLessThan(at('Fix it'));
    expect(at('Fix it')).toBeLessThan(at('Given back.'));
    expect(at('<li>cafe: stashed</li>')).toBeGreaterThan(at('Given back.'));
    expect(at('THE CARD')).toBeGreaterThan(at('cafe: stashed'));
  });

  it('gives the runner card its button, and the held facts', () => {
    const card = (takeover: TakeoverView) =>
      draw(
        <AssistantRunnerCard
          now={NOW}
          wallOff={false}
          usage={null}
          totals={null}
          runner={{ name: 'Nimbus', state: 'idle', claimKey: null, machine: 'galley', agent: null, why: null }}
          takeover={takeover}
        />,
      );

    expect(card(view({ kind: 'none' }))).toContain('>Take over Nimbus</button>');
    expect(card(view({ kind: 'waiting' }))).not.toContain('<button');

    const held = card(view({ kind: 'held', minutes: 12 }));
    expect(held).toContain('Taken over by you · 12 minutes');
    expect(held).toContain('>Give back</button>');
    expect(held).toContain('Its loop');
  });

  it('chips the conversation that holds its runner, and not one still asking', () => {
    const takeover = (state: 'asked' | 'held') => ({ state, when: 'after' as const, askedAt: '2026-03-01T11:00:00Z', heldAt: null });
    const list = (state: 'asked' | 'held') =>
      draw(<AssistantList now={NOW} conversations={[row('a', { takeover: takeover(state) })]} />);

    expect(list('held')).toContain('holds Nimbus');
    expect(list('asked')).not.toContain('holds Nimbus');
  });
});

describe('a person with no runner', () => {
  it('is told so and sent to get one', () => {
    const html = draw(<NoRunner />);
    expect(html).toContain('You have no runner yet');
    expect(html).toContain('href="/runner"');
    expect(html).toContain('Get the runner');
    expect(html).toContain('the tokens it spends are yours');
  });
});

describe('when a runner cannot answer', () => {
  const facts = (name: string, over: Partial<ConversationRunner> = {}): ConversationRunner => ({
    name,
    state: 'idle',
    where: null,
    agent: null,
    claimKey: null,
    why: null,
    lastSeenAt: '2026-03-01T11:58:00Z',
    live: true,
    paused: false,
    exhaustedUntil: null,
    agentDownKind: null,
    revoked: false,
    ...over,
  });
  const noticeFor = (
    runner: ConversationRunner,
    runners: ConversationRunner[] = [runner],
    cutOff = false,
    retry: { conversationId: string; text: string; restart: () => void } | null = null,
  ) =>
    draw(
      <AssistantNotice
        notice={pickNotice({ facts: runner, runners, cutOff }, NOW)}
        runners={runners}
        facts={runner}
        now={NOW}
        retry={retry}
        onMove={noop}
      />,
    );

  it('draws nothing where all is well', () => {
    expect(noticeFor(facts('Nimbus'))).toBe('');
  });

  it('says how long ago a cut-off runner went quiet, and offers Try again', () => {
    const html = noticeFor(facts('Nimbus'), undefined, true, { conversationId: 'c', text: 'Why?', restart: noop });
    expect(html).toContain('The answer was cut off.');
    expect(html).toContain('Nimbus stopped answering 2 minutes ago');
    expect(html).toContain('Try again');
    expect(noticeFor(facts('Nimbus'), undefined, true)).not.toContain('Try again');
  });

  it('offers another runner when usage is spent, and none when there is no other', () => {
    const out = facts('Nimbus', { exhaustedUntil: '2026-03-01T14:00:00Z' });
    const html = noticeFor(out, [out, facts('Pipette')]);
    expect(html).toContain('Nimbus is out of usage until');
    expect(html).toContain('Carry on with Pipette');
    expect(noticeFor(out)).not.toContain('Carry on with');
  });

  it('words a signed-out agent from the failure table, and links the runner', () => {
    const html = noticeFor(facts('Nimbus', { agentDownKind: 'signed-out' }));
    expect(html).toContain('Its agent is signed out');
    expect(html).toContain('Sign the agent in on that machine.');
    expect(html).toContain('href="/runners/Nimbus"');
    expect(noticeFor(facts('Nimbus', { agentDownKind: 'not-starting' }))).toContain('Its agent will not start');
  });

  it('sends a revoked runner’s person to a new conversation on another', () => {
    const revoked = facts('Nimbus', { revoked: true, live: false, state: 'off' });
    expect(noticeFor(revoked, [revoked, facts('Pipette')])).toContain('New conversation on Pipette');
  });

  it('gives an off runner’s own reason', () => {
    const html = noticeFor(facts('Nimbus', { state: 'off', why: 'switched off on this machine' }));
    expect(html).toContain('switched off on this machine');
  });

  it('lists every runner and when it was last seen where none is running', () => {
    const quiet = facts('Pipette', { live: false, lastSeenAt: '2026-03-01T11:59:20Z' });
    const never = facts('Quark', { live: false, lastSeenAt: null });
    const html = noticeFor(quiet, [quiet, never]);
    expect(html).toContain('None of your runners is running');
    expect(html).toContain('last seen 40 seconds ago');
    expect(html).toContain('never seen');
    expect(html).toContain('hatch go-to-work');
  });

  it('says one muted line for a paused runner', () => {
    expect(noticeFor(facts('Nimbus', { paused: true }))).toContain('Nimbus is paused');
  });

  it('draws the notice inside the thread’s log, after the turns', () => {
    const html = thread([line(1, 'user', 'Why?')], 'idle', { notice: <p>THE NOTICE</p> });
    expect(html.indexOf('Why?')).toBeLessThan(html.indexOf('THE NOTICE'));
  });

  it('tells a cut turn in a fixed sentence, not the stored line, and once where the notice tells it', () => {
    const events = [line(1, 'user', 'Why?'), line(2, 'cut', 'the runner stopped answering')];
    const html = thread(events, 'idle');
    expect(html).toContain('The answer was cut off.');
    expect(html).not.toContain('the runner stopped answering');

    const told = draw(
      <AssistantThread
        title="t"
        turns={turnsOf(events, 'idle')}
        pending={null}
        context={{ ...context('idle'), cutNoticed: turnsOf(events, 'idle')[0].turnId }}
      />,
    );
    expect(told).not.toContain('The answer was cut off.');
  });

  it('greys the box where it is locked', () => {
    const html = draw(
      <AssistantComposer value="" placeholder="Send is off until 2:00pm" hint="" locked onChange={noop} onSend={noop} />,
    );
    expect(html).toContain('hatch-assistant-box--locked');
    expect(html).toContain('placeholder="Send is off until 2:00pm"');
    expect(html).toMatch(/<textarea[^>]*disabled=""/);
  });

  it('leaves out Stop where there is nothing for it to reach', () => {
    const html = draw(
      <AssistantComposer value="" placeholder="" hint="" running noStop locked onChange={noop} onSend={noop} />,
    );
    expect(html).not.toContain('>Stop</button>');
  });

  it('will not let a runner that is off while live be picked', () => {
    const offLive = facts('Quark', { state: 'off', live: true, why: 'switched off' });
    const ok = facts('Nimbus');
    const html = draw(<RunnerPicker runners={[ok, offLive]} picked={ok} onPick={noop} />);
    const buttons = html.match(/<button[^>]*hatch-assistant-choice[^>]*>/g) ?? [];
    expect(buttons).toHaveLength(2);
    expect(buttons[0]).not.toContain('disabled');
    expect(buttons[1]).toContain('disabled');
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
