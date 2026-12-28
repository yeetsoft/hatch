import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { CARRIES_NONE, ChannelPicker, RemoveRoomDialog, RoomCard, type RoomTest } from './ChatRooms';
import type { ReadinessScheduleState } from './RoomReadinessSchedule';
import type { ChatChannel, ChatFlowScheduleRow, ChatReadinessScheduleRow, ChatReportScheduleRow, ChatRoom, Project } from '../types';

// The client reaches lib/clientLogger, which reads `window` at import, and
// there is no jsdom here.
vi.mock('../lib/clientLogger', () => ({ clientLogger: { error: () => {} } }));

const project = (id: number, key: string, name: string): Project => ({ id, key, name }) as Project;
const BOUND = [project(1, 'AER', 'Aerie'), project(2, 'BEE', 'Hive')];

const room = (over: Partial<ChatRoom> = {}): ChatRoom => ({
  id: 5,
  workspaceId: 7,
  channelId: 'C1',
  channelName: 'general',
  changelog: false,
  questions: false,
  problems: false,
  unownedProblems: false,
  allProjects: true,
  projectIds: [],
  filesMessages: false,
  ...over,
});

const noop = () => {};

const card = (r: ChatRoom, extra: { busy?: boolean; test?: RoomTest; failure?: string } = {}) =>
  renderToStaticMarkup(
    <RoomCard
      room={r}
      boundProjects={BOUND} boundIds={BOUND.map((p) => p.id)}
      busy={extra.busy ?? false}
      test={extra.test}
      failure={extra.failure}
      onPatch={noop}
      onTest={noop}
      onRemove={noop}
    />,
  );

describe('a room card', () => {
  it('names the channel and draws the four switches and the two choices', () => {
    const html = card(room());
    expect(html).toContain('#general');
    for (const label of ['Changelog', 'Questions', 'Problems', 'Problems that belong to no project']) {
      expect(html).toContain(label);
    }
    expect(html).toContain('Every bound project');
    expect(html).toContain('Chosen projects');
  });

  it('says under the no-project switch that it also carries the goose, the backups and runner failures', () => {
    const html = card(room());
    expect(html).toContain('Also the goose stopping, backups needing a person, and runner failures.');
    // of the four, only that one switch carries a hint (File every message has the other), and the checkbox points at it
    expect(html.match(/hatch-chat-room__hint/g)).toHaveLength(2);
    expect(html).toMatch(/aria-describedby="[^"]+-unownedProblems"/);
  });

  it('keeps File every message in a group of its own, with its hint, off until switched on', () => {
    const html = card(room());
    const files = html.slice(html.indexOf('aria-label="What it files"'), html.indexOf('aria-label="Which projects"'));
    expect(files).toContain('File every message');
    expect(files).toContain('Every message a person posts here becomes a ticket. Hatch must be in the channel.');
    expect(files).toMatch(/aria-describedby="[^"]+-filesMessages"/);
    expect(files).not.toContain('checked=""');
    expect(card(room({ filesMessages: true }))).toMatch(/type="checkbox" aria-describedby="[^"]+-filesMessages" checked=""/);
  });

  it('shows the switches as they stand', () => {
    const html = card(room({ changelog: true, problems: true }));
    // two switches and the all-projects radio
    expect(html.match(/checked=""/g)).toHaveLength(3);
  });

  it('offers no project list while the room carries every bound project', () => {
    const html = card(room());
    expect(html).not.toContain('Aerie');
    expect(html).not.toContain(CARRIES_NONE);
  });

  it('offers only this workspace\'s bound projects once chosen, ticking the chosen ones', () => {
    const html = card(room({ allProjects: false, projectIds: [2] }));
    expect(html).toContain('Aerie');
    expect(html).toContain('Hive');
    // the Chosen radio and the one ticked project
    expect(html.match(/checked=""/g)).toHaveLength(2);
    expect(html).not.toContain(CARRIES_NONE);
  });

  it('says exactly "This room carries no project." for chosen projects with none left', () => {
    const html = card(room({ allProjects: false, projectIds: [] }));
    expect(html).toContain('This room carries no project.');
  });

  it('never says every project outside the radio label', () => {
    const html = card(room({ allProjects: false, projectIds: [] }));
    expect(html.replaceAll('Every bound project', '')).not.toMatch(/every project/i);
    expect(html.replaceAll('Every bound project', '')).not.toMatch(/every bound project/i);
  });

  it('says the same where chosen is picked and nothing is bound', () => {
    const html = renderToStaticMarkup(
      <RoomCard
        room={room({ allProjects: false })}
        boundProjects={[]}
        boundIds={[]}
        busy={false}
        onPatch={noop}
        onTest={noop}
        onRemove={noop}
      />,
    );
    expect(html).toContain(CARRIES_NONE);
  });

  it('has a test button and a Remove room button, and no result before a test', () => {
    const html = card(room());
    expect(html).toContain('Send a test message');
    expect(html).toContain('Remove room');
    expect(html).not.toContain('role="status"');
  });

  it('says Sent in a status paragraph after a delivered test', () => {
    const html = card(room(), { test: { waiting: false, text: 'Sent' } });
    expect(html).toContain('<p role="status" class="hatch-chat-room__result">Sent</p>');
  });

  it('shows a refusal\'s sentence the same way', () => {
    const sentence = 'the app has not been invited to that channel; in Slack, add Hatch to it';
    const html = card(room(), { test: { waiting: false, text: sentence } });
    expect(html).toContain(`role="status"`);
    expect(html).toContain(sentence);
  });

  it('disables the test button, and marks it busy, while it waits', () => {
    const html = card(room(), { test: { waiting: true, text: null } });
    expect(html).toMatch(/aria-busy="true"[^>]*disabled=""[^>]*>Send a test message/);
  });

  it('disables the switches and Remove room while a change is in flight', () => {
    const html = card(room(), { busy: true });
    // four switches, File every message, two radios, Remove room
    expect(html.match(/disabled=""/g)).toHaveLength(8);
  });

  it('shows a failed change under the card', () => {
    expect(card(room(), { failure: 'that project is not bound' })).toContain('that project is not bound');
  });
});

describe("a room card's report schedule", () => {
  const read = (row: ChatReportScheduleRow | null) => ({
    state: { kind: 'read' as const, row },
    zone: 'Europe/Berlin',
    now: new Date('2027-01-20T12:00:00Z'),
    saving: false,
    onSave: async () => true,
    onRemove: async () => true,
  });
  const withSchedule = (r: ChatRoom, schedule: ReturnType<typeof read>, bound: Project[] = BOUND) =>
    renderToStaticMarkup(
      <RoomCard room={r} boundProjects={bound} boundIds={bound.map((p) => p.id)} busy={false} schedule={schedule} onPatch={noop} onTest={noop} onRemove={noop} />,
    );
  const sched = (over: Partial<ChatReportScheduleRow> = {}): ChatReportScheduleRow => ({
    roomId: 5,
    channelName: 'general',
    workspaceId: 7,
    workspaceName: 'Acme',
    projects: ['AER'],
    carriesOthers: false,
    changelog: false,
    questions: false,
    problems: false,
    schedule: null,
    lastPost: null,
    ...over,
  });

  it('does not say it needs a project while the project list is still being read', () => {
    const html = renderToStaticMarkup(
      <RoomCard
        room={room()}
        boundProjects={[]}
        boundIds={[1]}
        busy={false}
        schedule={read(sched())}
        onPatch={noop}
        onTest={noop}
        onRemove={noop}
      />,
    );
    expect(html).toContain('No progress report is scheduled.');
    expect(html).not.toContain('needs a project');
  });

  it('draws no schedule where the card is given none', () => {
    expect(card(room())).not.toContain('Progress report');
  });

  it('draws the line after the projects, and before the test button', () => {
    const html = withSchedule(room(), read(sched()));

    expect(html).toContain('No progress report is scheduled.');
    expect(html.indexOf('Every bound project')).toBeLessThan(html.indexOf('No progress report'));
    expect(html.indexOf('No progress report')).toBeLessThan(html.indexOf('Send a test message'));
  });

  it('keeps it apart from the switches', () => {
    const html = withSchedule(room(), read(sched()));

    // the four posts and File every message; the schedule adds none
    expect(html.match(/type="checkbox"/g)).toHaveLength(5);
  });

  it('says a report needs a project where chosen projects carry none', () => {
    const html = withSchedule(room({ allProjects: false, projectIds: [] }), read(null));

    expect(html).toContain('A progress report needs a project, and this room carries none.');
    expect(html).toContain(CARRIES_NONE);
  });

  it('says it where every bound project is chosen and none is bound', () => {
    const html = withSchedule(room(), read(null), []);

    expect(html).toContain('A progress report needs a project, and this room carries none.');
    expect(html).not.toContain(CARRIES_NONE);
  });

  it('names the schedule for its room', () => {
    expect(withSchedule(room(), read(sched()))).toContain('aria-label="Progress report, #general"');
  });
});

describe("a room card's flow schedule", () => {
  const flowRow = (schedule: ChatFlowScheduleRow['schedule'] = null): ChatFlowScheduleRow => ({
    roomId: 5,
    channelName: 'general',
    workspaceId: 7,
    workspaceName: 'Acme',
    projects: ['AER'],
    carriesOthers: false,
    schedule,
  });
  const flow = (r: ChatFlowScheduleRow | null) => ({
    state: { kind: 'read' as const, row: r },
    zone: 'Europe/Berlin',
    now: new Date('2027-01-20T12:00:00Z'),
    saving: false,
    onSave: async () => true,
    onRemove: async () => true,
    onPostNow: async () => 'Queued',
  });
  const progress = {
    state: { kind: 'read' as const, row: null },
    zone: 'Europe/Berlin',
    now: new Date('2027-01-20T12:00:00Z'),
    saving: false,
    onSave: async () => true,
    onRemove: async () => true,
  };
  const drawn = (r: ChatRoom, props: { flow?: ReturnType<typeof flow>; schedule?: typeof progress }) =>
    renderToStaticMarkup(
      <RoomCard room={r} boundProjects={BOUND} boundIds={BOUND.map((p) => p.id)} busy={false} {...props} onPatch={noop} onTest={noop} onRemove={noop} />,
    );

  it('draws no flow line where the card is given none', () => {
    const html = drawn(room(), { schedule: progress });

    expect(html).toContain('No progress report is scheduled.');
    expect(html).not.toContain('Flow report');
    expect(html).not.toContain('flow report');
  });

  it('draws both lines, the flow line under the progress report\'s', () => {
    const html = drawn(room(), { schedule: progress, flow: flow(flowRow()) });

    expect(html).toContain('No progress report is scheduled.');
    expect(html).toContain('No flow report is scheduled.');
    expect(html.indexOf('No progress report')).toBeLessThan(html.indexOf('No flow report'));
    expect(html.indexOf('No flow report')).toBeLessThan(html.indexOf('Send a test message'));
  });

  it('adds no switch', () => {
    expect(drawn(room(), { flow: flow(flowRow()) }).match(/type="checkbox"/g)).toHaveLength(5);
  });

  it('says a flow report needs a project where the room carries none', () => {
    const html = drawn(room({ allProjects: false, projectIds: [] }), { flow: flow(null) });

    expect(html).toContain('A flow report needs a project, and this room carries none.');
  });
});

describe("a room card's readiness schedule", () => {
  const readinessRow = (schedule: ChatReadinessScheduleRow['schedule'] = null): ChatReadinessScheduleRow => ({
    roomId: 5,
    channelName: 'general',
    workspaceId: 7,
    workspaceName: 'Acme',
    projects: ['AER'],
    carriesOthers: false,
    schedule,
  });
  const at = {
    zone: 'Europe/Berlin',
    now: new Date('2027-01-20T12:00:00Z'),
    saving: false,
    onSave: async () => true,
    onRemove: async () => true,
  };
  const progress = { ...at, state: { kind: 'read' as const, row: null } };
  const flow = { ...at, state: { kind: 'read' as const, row: null }, onPostNow: async () => 'Queued' };
  const readiness = (state: ReadinessScheduleState) => ({
    ...at,
    state,
    areas: async () => [],
    onPostNow: async () => 'Queued',
  });
  const drawn = (r: ChatRoom, state: ReadinessScheduleState | null) =>
    renderToStaticMarkup(
      <RoomCard
        room={r}
        boundProjects={BOUND} boundIds={BOUND.map((p) => p.id)}
        busy={false}
        schedule={progress}
        flow={flow}
        readiness={state ? readiness(state) : undefined}
        onPatch={noop}
        onTest={noop}
        onRemove={noop}
      />,
    );

  it('draws no readiness line where the card is given none', () => {
    const html = drawn(room(), null);

    expect(html).not.toContain('readiness post');
    expect(html).not.toContain('Readiness');
  });

  it('draws the three lines in order: progress, readiness, flow', () => {
    const html = drawn(room(), { kind: 'read', row: readinessRow() });

    expect(html).toContain('No progress report is scheduled.');
    expect(html).toContain('No readiness post is scheduled.');
    expect(html).toContain('No flow report is scheduled.');
    expect(html.indexOf('No progress report')).toBeLessThan(html.indexOf('No readiness post'));
    expect(html.indexOf('No readiness post')).toBeLessThan(html.indexOf('No flow report'));
    expect(html.indexOf('No flow report')).toBeLessThan(html.indexOf('Send a test message'));
  });

  it('says a failed readiness read on its own line, with the other two drawn', () => {
    const html = drawn(room(), { kind: 'failed' });

    expect(html).toContain('Could not read the readiness schedule.');
    expect(html).toContain('No progress report is scheduled.');
    expect(html).toContain('No flow report is scheduled.');
    expect(html).not.toContain('Could not read the report schedule.');
    expect(html).not.toContain('Could not read the flow schedule.');
  });

  it('adds no switch', () => {
    expect(drawn(room(), { kind: 'read', row: readinessRow() }).match(/type="checkbox"/g)).toHaveLength(5);
  });

  it('says a readiness post needs a project where the room carries none', () => {
    const html = drawn(room({ allProjects: false, projectIds: [] }), { kind: 'read', row: null });

    expect(html).toContain('A readiness post needs a project, and this room carries none.');
  });
});

describe('the channel picker', () => {
  const channels: ChatChannel[] = [
    { id: 'C1', name: 'general', isPrivate: false, isMember: true },
    { id: 'C2', name: 'announcements', isPrivate: false, isMember: false },
    { id: 'C3', name: 'leaders', isPrivate: true, isMember: true },
  ];
  const picker = (rooms: ChatRoom[] = []) =>
    renderToStaticMarkup(<ChannelPicker state={{ kind: 'channels', channels }} rooms={rooms} onPick={noop} />);

  it('lists every channel by name', () => {
    const html = picker();
    for (const name of ['#general', '#announcements', '#leaders']) expect(html).toContain(name);
  });

  it('draws the channels in order of name, whatever order they came in', () => {
    const html = picker();
    const at = (name: string) => html.indexOf(`#${name}`);
    expect(at('announcements')).toBeGreaterThan(-1);
    expect(at('announcements')).toBeLessThan(at('general'));
    expect(at('general')).toBeLessThan(at('leaders'));
  });

  it('gives a channel the app is in a plain row', () => {
    const html = picker();
    expect(html.match(/Not invited yet/g)).toHaveLength(1);
    expect(html).not.toContain('Already a room');
  });

  it('tells a non-member channel to be invited in Slack', () => {
    expect(picker()).toContain('Not invited yet. In Slack, open the channel and add Hatch.');
  });

  it('marks a private channel', () => {
    expect(picker().match(/Private/g)).toHaveLength(1);
  });

  it('marks a channel that is already a room, and disables its button', () => {
    const html = picker([room({ channelId: 'C1' })]);
    expect(html).toContain('Already a room');
    expect(html.match(/disabled=""/g)).toHaveLength(1);
    expect(html).toMatch(/aria-label="Add general"[^>]*disabled=""|disabled=""[^>]*aria-label="Add general"/);
  });

  it('says it is reading while the channels load', () => {
    const html = renderToStaticMarkup(<ChannelPicker state={{ kind: 'loading' }} rooms={[]} onPick={noop} />);
    expect(html).toContain('Reading the channels');
    expect(html).not.toContain('<ul');
  });

  it('shows the sentence on a refusal, and no list', () => {
    const html = renderToStaticMarkup(
      <ChannelPicker state={{ kind: 'error', message: 'Slack could not be reached; try again' }} rooms={[]} onPick={noop} />,
    );
    expect(html).toContain('Slack could not be reached; try again');
    expect(html).toContain('text-danger');
    expect(html).not.toContain('<ul');
  });
});

describe('the remove room dialog', () => {
  it('draws nothing while nothing waits', () => {
    const html = renderToStaticMarkup(<RemoveRoomDialog room={null} busy={false} onClose={noop} onConfirm={noop} />);
    expect(html).not.toContain('Remove room');
  });

  it('names the channel and carries the confirm and a way out', () => {
    const html = renderToStaticMarkup(<RemoveRoomDialog room={room()} busy={false} onClose={noop} onConfirm={noop} />);
    expect(html).toContain('Remove room #general?');
    expect(html).toContain('Leave it');
    expect(html).toContain('>Remove room<');
  });
});
