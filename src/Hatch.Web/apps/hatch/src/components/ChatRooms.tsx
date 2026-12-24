import { useCallback, useEffect, useId, useRef, useState } from 'react';
import { Button, Modal, Text } from '@hatch/ui';
import {
  createChatRoom,
  deleteChatRoom,
  deleteFlowSchedule,
  deleteReportSchedule,
  getChatChannels,
  getChatRooms,
  getFlowSchedules,
  getReadiness,
  getReadinessSchedules,
  getReportSchedules,
  postFlowNow,
  putFlowSchedule,
  putReportSchedule,
  testChatRoom,
  updateChatRoom,
} from '../api/client';
import { sortChannels, sortRooms } from '../lib/chatOrder';
import { message } from '../lib/errors';
import type { FlowFields } from '../lib/flowSchedule';
import { postReadiness, removeReadiness, saveReadiness, type ReadinessFields } from '../lib/readinessSchedule';
import { postedSentence, readerZone, type RowFields } from '../lib/reportSchedule';
import type {
  ChatChannel,
  ChatFlowScheduleRow,
  ChatReadinessScheduleRow,
  ChatReportScheduleRow,
  ChatRoom,
  ChatRoomPatch,
  ChatWorkspace,
  Project,
  ReadinessProject,
} from '../types';
import { RoomFlowSchedule, type FlowScheduleState } from './RoomFlowSchedule';
import { RoomReadinessSchedule, type ReadinessScheduleState } from './RoomReadinessSchedule';
import { RoomSchedule, type ScheduleState } from './RoomSchedule';

/** What a card needs to draw its report schedule: where the read stands, the reader's zone and the
    clock, and the two writes. A card given none draws no schedule line. */
export interface RoomScheduleProps {
  state: ScheduleState;
  zone: string;
  now: Date;
  saving: boolean;
  onSave: (fields: RowFields) => Promise<boolean>;
  onRemove: () => Promise<boolean>;
}

/** What a card needs to draw its flow report schedule: where the read stands, the reader's zone and the
    clock, the two writes, and posting one now. A card given none draws no flow line. */
export interface RoomFlowScheduleProps {
  state: FlowScheduleState;
  zone: string;
  now: Date;
  saving: boolean;
  onSave: (fields: FlowFields) => Promise<boolean>;
  onRemove: () => Promise<boolean>;
  onPostNow: (everyHours: number) => Promise<string>;
}

/** What a card needs to draw its readiness schedule: where the read stands, the reader's zone and the clock, the areas of
    the projects it carries, the two writes, and posting one now. A card given none draws no readiness line. */
export interface RoomReadinessScheduleProps {
  state: ReadinessScheduleState;
  zone: string;
  now: Date;
  saving: boolean;
  areas: () => Promise<ReadinessProject[]>;
  onSave: (fields: ReadinessFields) => Promise<boolean>;
  onRemove: () => Promise<boolean>;
  onPostNow: (fields: ReadinessFields) => Promise<string>;
}

/** What a room's Send a test message button has to say: still waiting, or the
    line to show. `text` is "Sent" or the refusal's sentence. */
export interface RoomTest {
  waiting: boolean;
  text: string | null;
}

/** The carries-none sentence. Chosen projects with none ticked posts nothing,
    and says so in these words rather than reading as every project. */
export const CARRIES_NONE = 'This room carries no project.';

/** Where the channel list stands: asked for, refused, or read. */
export type ChannelState =
  | { kind: 'loading' }
  | { kind: 'error'; message: string }
  | { kind: 'channels'; channels: ChatChannel[] };

/**
 * The rooms one workspace posts to, and the way to add one.
 *
 * It re-reads the rooms whenever the workspace's bound set changes: unbinding a
 * project takes it from a room's chosen list on the server, and the page asks
 * the server what is left rather than guessing.
 */
export function ChatRooms({ workspace, projects }: { workspace: ChatWorkspace; projects: Project[] }) {
  const [rooms, setRooms] = useState<ChatRoom[] | null>(null);
  const [failure, setFailure] = useState<string | null>(null);
  const [busyRooms, setBusyRooms] = useState<number[]>([]);
  const [roomFailures, setRoomFailures] = useState<Record<number, string>>({});
  const [tests, setTests] = useState<Record<number, RoomTest>>({});
  const [picker, setPicker] = useState<ChannelState | null>(null);
  const [pickFailure, setPickFailure] = useState<string | null>(null);
  const [pending, setPending] = useState<ChatRoom | null>(null);
  const [removing, setRemoving] = useState(false);
  // The schedules, by room: a room that carries no project has no row. Read apart from the rooms, so a
  // failed read says so on the cards and never hides them.
  const [schedules, setSchedules] = useState<Record<number, ChatReportScheduleRow> | 'failed' | null>(null);
  // The flow schedules, read the same way and for the same reason: a failed read says so on the cards.
  const [flowSchedules, setFlowSchedules] = useState<Record<number, ChatFlowScheduleRow> | 'failed' | null>(null);
  // The readiness schedules, read the same way and for the same reason: a failed read says so on the cards.
  const [readinessSchedules, setReadinessSchedules] = useState<Record<number, ChatReadinessScheduleRow> | 'failed' | null>(null);
  const [savingRooms, setSavingRooms] = useState<number[]>([]);
  const [zone] = useState(readerZone);
  const now = new Date();

  const bound = workspace.projectIds.join(',');
  const boundProjects = projects.filter((p) => workspace.projectIds.includes(p.id));

  // Only the newest read is kept: a slow answer to an older one must not
  // overwrite what a later read already found.
  const latest = useRef(0);
  const latestSchedules = useRef(0);
  const latestFlow = useRef(0);
  const latestReadiness = useRef(0);

  /** This workspace's schedules, by room. Only the newest read is kept. */
  const readSchedules = useCallback(async () => {
    const mine = ++latestSchedules.current;
    try {
      const rows = await getReportSchedules();
      const found = Object.fromEntries(rows.filter((r) => r.workspaceId === workspace.id).map((r) => [r.roomId, r]));
      if (mine === latestSchedules.current) setSchedules(found);
    } catch {
      if (mine === latestSchedules.current) setSchedules('failed');
    }
  }, [workspace.id]);

  /** This workspace's flow schedules, by room. Only the newest read is kept. */
  const readFlowSchedules = useCallback(async () => {
    const mine = ++latestFlow.current;
    try {
      const rows = await getFlowSchedules();
      const found = Object.fromEntries(rows.filter((r) => r.workspaceId === workspace.id).map((r) => [r.roomId, r]));
      if (mine === latestFlow.current) setFlowSchedules(found);
    } catch {
      if (mine === latestFlow.current) setFlowSchedules('failed');
    }
  }, [workspace.id]);

  /** This workspace's readiness schedules, by room. Only the newest read is kept. */
  const readReadinessSchedules = useCallback(async () => {
    const mine = ++latestReadiness.current;
    try {
      const rows = await getReadinessSchedules();
      const found = Object.fromEntries(rows.filter((r) => r.workspaceId === workspace.id).map((r) => [r.roomId, r]));
      if (mine === latestReadiness.current) setReadinessSchedules(found);
    } catch {
      if (mine === latestReadiness.current) setReadinessSchedules('failed');
    }
  }, [workspace.id]);

  const load = useCallback(async () => {
    const mine = ++latest.current;
    // The schedules are further reads: their failure must not hide the rooms.
    void readSchedules();
    void readFlowSchedules();
    void readReadinessSchedules();
    try {
      const read = await getChatRooms(workspace.id);
      if (mine === latest.current) {
        setRooms(sortRooms(read));
        setFailure(null);
      }
    } catch (err) {
      if (mine === latest.current) setFailure(message(err));
    }
  }, [workspace.id, readSchedules, readFlowSchedules, readReadinessSchedules]);

  // `bound` is read only to re-run the effect when the set changes.
  useEffect(() => {
    void load();
  }, [load, bound]);

  function working(id: number, on: boolean) {
    setBusyRooms((ids) => (on ? [...ids, id] : ids.filter((x) => x !== id)));
  }

  async function patch(room: ChatRoom, change: ChatRoomPatch) {
    working(room.id, true);
    try {
      const updated = await updateChatRoom(room.id, change);
      setRooms((list) => list?.map((r) => (r.id === updated.id ? updated : r)) ?? list);
      setRoomFailures((f) => ({ ...f, [room.id]: '' }));
      // A room can gain or lose its schedule row by the projects it carries; a switch cannot.
      if ('allProjects' in change || 'projectIds' in change) {
        void readSchedules();
        void readFlowSchedules();
        void readReadinessSchedules();
      }
    } catch (err) {
      setRoomFailures((f) => ({ ...f, [room.id]: message(err) }));
    } finally {
      working(room.id, false);
    }
  }

  /** A schedule written or removed. Saving is its own list, so the switches stay usable meanwhile; a
      refused write is a sentence on the card, and the editor stays open. */
  async function writeSchedule(
    room: ChatRoom,
    write: () => Promise<unknown>,
    reread: () => Promise<void> = readSchedules,
  ): Promise<boolean> {
    setSavingRooms((ids) => [...ids, room.id]);
    try {
      await write();
      setRoomFailures((f) => ({ ...f, [room.id]: '' }));
      await reread();
      return true;
    } catch (err) {
      setRoomFailures((f) => ({ ...f, [room.id]: message(err) }));
      return false;
    } finally {
      setSavingRooms((ids) => ids.filter((x) => x !== room.id));
    }
  }

  const saveSchedule = (room: ChatRoom, f: RowFields) =>
    writeSchedule(room, () =>
      putReportSchedule(room.id, {
        every: f.every,
        weekday: f.weekday,
        at: f.at,
        timeZone: zone,
        written: f.written,
        attachPdf: f.attachPdf,
      }),
    );
  const removeSchedule = (room: ChatRoom) => writeSchedule(room, () => deleteReportSchedule(room.id));

  // A flow schedule is its own row: saving or removing it leaves the progress schedule as it was.
  const saveFlow = (room: ChatRoom, f: FlowFields) =>
    writeSchedule(
      room,
      () => putFlowSchedule(room.id, { everyHours: f.everyHours, startsAt: f.from, timeZone: zone }),
      readFlowSchedules,
    );
  const removeFlow = (room: ChatRoom) =>
    writeSchedule(room, () => deleteFlowSchedule(room.id), readFlowSchedules);

  /** Queues one flow report now and answers the sentence to show on the card, which is the server's
      reason where nothing was queued. The schedule is not touched. */
  async function postFlow(room: ChatRoom, everyHours: number): Promise<string> {
    try {
      return postedSentence(await postFlowNow(room.id, { everyHours, timeZone: zone }));
    } catch (err) {
      return message(err);
    }
  }

  // A readiness schedule is its own row: saving or removing it leaves the other two schedules and the switches as they were.
  const saveReadinessSchedule = (room: ChatRoom, f: ReadinessFields) =>
    writeSchedule(room, () => saveReadiness(room.id, f, zone), readReadinessSchedules);
  const removeReadinessSchedule = (room: ChatRoom) =>
    writeSchedule(room, () => removeReadiness(room.id), readReadinessSchedules);

  /** The areas of the projects a room carries: the readiness read, narrowed to the keys its row names. */
  async function areasOf(room: ChatRoom): Promise<ReadinessProject[]> {
    const keys = readinessSchedules && readinessSchedules !== 'failed' ? (readinessSchedules[room.id]?.projects ?? []) : [];
    const read = await getReadiness();
    return read.projects.filter((p) => keys.includes(p.key));
  }

  async function test(room: ChatRoom) {
    setTests((t) => ({ ...t, [room.id]: { waiting: true, text: null } }));
    try {
      const result = await testChatRoom(room.id);
      const text = result.delivered ? 'Sent' : (result.reason ?? 'Slack did not take the message.');
      setTests((t) => ({ ...t, [room.id]: { waiting: false, text } }));
    } catch (err) {
      setTests((t) => ({ ...t, [room.id]: { waiting: false, text: message(err) } }));
    }
  }

  async function openPicker() {
    setPicker({ kind: 'loading' });
    setPickFailure(null);
    try {
      setPicker({ kind: 'channels', channels: await getChatChannels(workspace.id) });
    } catch (err) {
      setPicker({ kind: 'error', message: message(err) });
    }
  }

  async function pick(channel: ChatChannel) {
    setPickFailure(null);
    try {
      await createChatRoom(workspace.id, {
        channelId: channel.id,
        channelName: channel.name,
        changelog: false,
        questions: false,
        problems: false,
        unownedProblems: false,
        allProjects: true,
        filesMessages: false,
      });
    } catch (err) {
      setPickFailure(message(err));
    } finally {
      await load();
    }
  }

  async function remove(room: ChatRoom) {
    setRemoving(true);
    try {
      await deleteChatRoom(room.id);
      setFailure(null);
    } catch (err) {
      setFailure(message(err));
    } finally {
      setRemoving(false);
      setPending(null);
      await load();
    }
  }

  return (
    <div className="hatch-chat-rooms" role="group" aria-label={`Rooms on ${workspace.name}`}>
      {failure && <p className="text-danger">{failure}</p>}
      {rooms === null && !failure && <Text tone="muted">Reading the rooms…</Text>}
      {rooms?.length === 0 && <Text tone="muted">No room is set up on {workspace.name}.</Text>}
      {rooms?.map((room) => (
        <RoomCard
          key={room.id}
          room={room}
          boundProjects={boundProjects}
          boundIds={workspace.projectIds}
          busy={busyRooms.includes(room.id)}
          failure={roomFailures[room.id] || null}
          test={tests[room.id]}
          schedule={{
            state:
              schedules === null ? { kind: 'loading' } : schedules === 'failed' ? { kind: 'failed' } : { kind: 'read', row: schedules[room.id] ?? null },
            zone,
            now,
            saving: savingRooms.includes(room.id),
            onSave: (f) => saveSchedule(room, f),
            onRemove: () => removeSchedule(room),
          }}
          flow={{
            state:
              flowSchedules === null
                ? { kind: 'loading' }
                : flowSchedules === 'failed'
                  ? { kind: 'failed' }
                  : { kind: 'read', row: flowSchedules[room.id] ?? null },
            zone,
            now,
            saving: savingRooms.includes(room.id),
            onSave: (f) => saveFlow(room, f),
            onRemove: () => removeFlow(room),
            onPostNow: (hours) => postFlow(room, hours),
          }}
          readiness={{
            state:
              readinessSchedules === null
                ? { kind: 'loading' }
                : readinessSchedules === 'failed'
                  ? { kind: 'failed' }
                  : { kind: 'read', row: readinessSchedules[room.id] ?? null },
            zone,
            now,
            saving: savingRooms.includes(room.id),
            areas: () => areasOf(room),
            onSave: (f) => saveReadinessSchedule(room, f),
            onRemove: () => removeReadinessSchedule(room),
            onPostNow: (f) => postReadiness(room.id, f, zone),
          }}
          onPatch={(change) => void patch(room, change)}
          onTest={() => void test(room)}
          onRemove={() => setPending(room)}
        />
      ))}

      <div className="hatch-form-actions">
        <Button onClick={() => void openPicker()} disabled={picker?.kind === 'loading'}>
          Add a room
        </Button>
        {picker && <Button onClick={() => setPicker(null)}>Close</Button>}
      </div>
      {picker && (
        <>
          <ChannelPicker state={picker} rooms={rooms ?? []} onPick={(c) => void pick(c)} />
          {pickFailure && <p className="text-danger">{pickFailure}</p>}
        </>
      )}

      <RemoveRoomDialog room={pending} busy={removing} onClose={() => setPending(null)} onConfirm={(r) => void remove(r)} />
    </div>
  );
}

/** The fields a room's switches set, each with its label and, where the label alone
    would not say what it carries, a line under it. */
const SWITCHES: readonly (readonly [field: 'changelog' | 'questions' | 'problems' | 'unownedProblems', label: string, hint?: string])[] = [
  ['changelog', 'Changelog'],
  ['questions', 'Questions'],
  ['problems', 'Problems'],
  [
    'unownedProblems',
    'Problems that belong to no project',
    'Also the goose stopping, backups needing a person, and runner failures.',
  ],
];

/**
 * One room: the channel, its four post switches, whether it files every message,
 * which projects it carries, and the test and remove buttons. Everything arrives as props, so it renders without
 * a network.
 */
export function RoomCard({
  room,
  boundProjects,
  boundIds,
  busy,
  failure,
  test,
  schedule,
  flow,
  readiness,
  onPatch,
  onTest,
  onRemove,
}: {
  room: ChatRoom;
  /** This workspace's bound projects, and only those: a room can choose from nothing else. */
  boundProjects: Project[];
  /** The ids bound to this workspace, known before the project read answers. */
  boundIds: number[];
  busy: boolean;
  failure?: string | null;
  test?: RoomTest;
  /** The room's report schedule. Left out, the card draws no schedule line. */
  schedule?: RoomScheduleProps;
  /** The room's flow report schedule. Left out, the card draws no flow line. */
  flow?: RoomFlowScheduleProps;
  /** The room's readiness schedule. Left out, the card draws no readiness line. */
  readiness?: RoomReadinessScheduleProps;
  onPatch: (change: ChatRoomPatch) => void;
  onTest: () => void;
  onRemove: () => void;
}) {
  const hintId = useId();
  const carriesNone = !room.allProjects && room.projectIds.length === 0;
  // A room with no project has no schedule row, and a report has nothing to say for it. Every bound
  // project with none bound carries none too, though the sentence above is for chosen projects only.
  const noProject = room.allProjects ? boundIds.length === 0 : room.projectIds.length === 0;
  const waiting = test?.waiting ?? false;

  function tick(project: Project, on: boolean) {
    const next = on ? [...room.projectIds, project.id] : room.projectIds.filter((id) => id !== project.id);
    onPatch({ projectIds: next });
  }

  return (
    <section className="hatch-chat-room" aria-label={`Room ${room.channelName}`}>
      <h3 className="hatch-chat-room__name">#{room.channelName}</h3>

      <div role="group" aria-label="What it posts" className="hatch-chat-room__switches">
        {SWITCHES.map(([field, label, hint]) => (
          <div key={field} className="hatch-chat-room__option">
            <label className="hatch-chat-room__switch">
              <input
                type="checkbox"
                checked={room[field]}
                disabled={busy}
                aria-describedby={hint ? `${hintId}-${field}` : undefined}
                onChange={(e) => onPatch({ [field]: e.target.checked })}
              />
              {label}
            </label>
            {hint && (
              <Text tone="muted" as="span" id={`${hintId}-${field}`} className="hatch-chat-room__hint">
                {hint}
              </Text>
            )}
          </div>
        ))}
      </div>

      <div role="group" aria-label="What it files" className="hatch-chat-room__switches">
        <div className="hatch-chat-room__option">
          <label className="hatch-chat-room__switch">
            <input
              type="checkbox"
              checked={room.filesMessages}
              disabled={busy}
              aria-describedby={`${hintId}-filesMessages`}
              onChange={(e) => onPatch({ filesMessages: e.target.checked })}
            />
            File every message
          </label>
          <Text tone="muted" as="span" id={`${hintId}-filesMessages`} className="hatch-chat-room__hint">
            Every message a person posts here becomes a ticket. Hatch must be in the channel.
          </Text>
        </div>
      </div>

      <div role="radiogroup" aria-label="Which projects" className="hatch-chat-room__scope">
        <label className="hatch-chat-room__switch">
          <input
            type="radio"
            name={`room-${room.id}-scope`}
            checked={room.allProjects}
            disabled={busy}
            onChange={() => onPatch({ allProjects: true })}
          />
          Every bound project
        </label>
        <label className="hatch-chat-room__switch">
          <input
            type="radio"
            name={`room-${room.id}-scope`}
            checked={!room.allProjects}
            disabled={busy}
            onChange={() => onPatch({ allProjects: false })}
          />
          Chosen projects
        </label>
      </div>

      {!room.allProjects && (
        <div role="group" aria-label={`Projects ${room.channelName} carries`} className="hatch-chat-room__chosen">
          {boundProjects.map((project) => (
            <label key={project.id} className="hatch-chat-room__switch">
              <input
                type="checkbox"
                checked={room.projectIds.includes(project.id)}
                disabled={busy}
                onChange={(e) => tick(project, e.target.checked)}
              />
              <span className="hatch-chat-projects__key">{project.key}</span> {project.name}
            </label>
          ))}
        </div>
      )}
      {carriesNone && <p className="hatch-chat-room__none">{CARRIES_NONE}</p>}

      {schedule && (
        <RoomSchedule
          roomId={room.id}
          channelName={room.channelName}
          state={schedule.state}
          zone={schedule.zone}
          now={schedule.now}
          carriesNone={noProject}
          saving={schedule.saving}
          onSave={schedule.onSave}
          onRemove={schedule.onRemove}
        />
      )}

      {readiness && (
        <RoomReadinessSchedule
          roomId={room.id}
          channelName={room.channelName}
          state={readiness.state}
          zone={readiness.zone}
          now={readiness.now}
          carriesNone={noProject}
          saving={readiness.saving}
          areas={readiness.areas}
          onSave={readiness.onSave}
          onRemove={readiness.onRemove}
          onPostNow={readiness.onPostNow}
        />
      )}

      {flow && (
        <RoomFlowSchedule
          roomId={room.id}
          channelName={room.channelName}
          state={flow.state}
          zone={flow.zone}
          now={flow.now}
          carriesNone={noProject}
          saving={flow.saving}
          onSave={flow.onSave}
          onRemove={flow.onRemove}
          onPostNow={flow.onPostNow}
        />
      )}

      {failure && <p className="text-danger">{failure}</p>}

      <div className="hatch-chat-room__actions">
        <Button loading={waiting} disabled={waiting} onClick={onTest}>
          Send a test message
        </Button>
        <Button variant="danger" disabled={busy} onClick={onRemove}>
          Remove room
        </Button>
      </div>
      {test?.text && (
        <p role="status" className="hatch-chat-room__result">
          {test.text}
        </p>
      )}
    </section>
  );
}

/** The channels the token can see, each with whether it can be added. */
export function ChannelPicker({
  state,
  rooms,
  onPick,
}: {
  state: ChannelState;
  rooms: ChatRoom[];
  onPick: (channel: ChatChannel) => void;
}) {
  if (state.kind === 'loading') return <Text tone="muted">Reading the channels…</Text>;
  if (state.kind === 'error') return <p className="text-danger">{state.message}</p>;
  if (state.channels.length === 0) return <Text tone="muted">The app can see no channel.</Text>;

  const taken = new Set(rooms.map((r) => r.channelId));

  return (
    <ul className="hatch-chat-picker" aria-label="Channels">
      {sortChannels(state.channels).map((channel) => {
        const already = taken.has(channel.id);
        return (
          <li key={channel.id} className="hatch-chat-channel">
            <span className="hatch-chat-channel__name">
              <strong>#{channel.name}</strong>
              {channel.isPrivate && <span className="hatch-chat-channel__mark"> Private</span>}
            </span>
            <span className="hatch-chat-channel__note">
              {already ? 'Already a room' : !channel.isMember ? 'Not invited yet. In Slack, open the channel and add Hatch.' : ''}
            </span>
            <Button disabled={already} aria-label={`Add ${channel.name}`} onClick={() => onPick(channel)}>
              Add
            </Button>
          </li>
        );
      })}
    </ul>
  );
}

/** The question Remove room waits on. Only its confirm button deletes. */
export function RemoveRoomDialog({
  room,
  busy,
  onClose,
  onConfirm,
}: {
  room: ChatRoom | null;
  busy: boolean;
  onClose: () => void;
  onConfirm: (room: ChatRoom) => void;
}) {
  return (
    <Modal open={room !== null} onClose={onClose} title={`Remove room #${room?.channelName ?? ''}?`}>
      {room && (
        <div className="hatch-claim-clear">
          <p>
            Hatch stops posting to #{room.channelName}. Nothing in the channel itself is touched, and it can be set up as a
            room again.
          </p>
          <div className="hatch-form-actions">
            <Button onClick={onClose}>Leave it</Button>
            <Button variant="danger" loading={busy} onClick={() => onConfirm(room)}>
              Remove room
            </Button>
          </div>
        </div>
      )}
    </Modal>
  );
}
