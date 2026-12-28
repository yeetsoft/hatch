import { useEffect, useMemo, useState } from 'react';
import { Button, Modal } from '@hatch/ui';
import { getReadiness, getReadinessSchedules } from '../api/client';
import { message } from '../lib/errors';
import {
  NO_READINESS_ROOMS,
  nothingTicked,
  postReadiness,
  readinessCarriesLine,
  readinessChanged,
  readinessFieldsFromRow,
  readinessScopeSentence,
  removeReadiness,
  saveReadiness,
  DEFAULT_READINESS_FIELDS,
  type ReadinessFields,
} from '../lib/readinessSchedule';
import { readerZone, roomLabel, rowValid } from '../lib/reportSchedule';
import type { ChatReadinessScheduleRow, Project, ReadinessProject } from '../types';
import { ReadinessScheduleFields } from './ReadinessScheduleFields';
import { WithChatLink } from './ReportScheduleDialog';

/** What a room says under its row: a sentence, and whether it is bad news. */
export interface RoomNote {
  text: string;
  refused: boolean;
}

/** A room of the dialog: its row, and the projects it carries that the reader may see, with their areas. */
export interface ReadinessRoom {
  row: ChatReadinessScheduleRow;
  projects: ReadinessProject[];
}

type Load = { kind: 'loading' } | { kind: 'error'; message: string } | { kind: 'rooms'; rooms: ReadinessRoom[] };

/** Whether a room is ticked and has areas and none of them is ticked: nothing would be posted. */
export const roomBlocked = (room: ReadinessRoom, f: ReadinessFields | undefined): boolean =>
  f !== undefined && f.ticked && nothingTicked(room.projects, f.leaveOut);

/** Whether Save and Post one now may be pressed for these rooms: every ticked room has a time and an area to post. */
export function roomsSendable(rooms: readonly ReadinessRoom[], fields: Record<number, ReadinessFields>): boolean {
  return rooms.every((room) => {
    const f = fields[room.row.roomId];
    return f === undefined || (rowValid(f) && !roomBlocked(room, f));
  });
}

/**
 * What Save writes: each room whose fields changed. A ticked room is set; an unticked one that had a schedule loses it.
 * A room that did not change is not written. Answers each room's refusal, or null where it was taken.
 */
export async function saveRooms(
  rooms: readonly ReadinessRoom[],
  initial: Record<number, ReadinessFields>,
  fields: Record<number, ReadinessFields>,
  zone: string,
): Promise<{ roomId: number; text: string | null }[]> {
  const changed = rooms.filter((room) => readinessChanged(initial[room.row.roomId], fields[room.row.roomId]));

  return Promise.all(
    changed.map(async ({ row }) => {
      const f = fields[row.roomId];
      try {
        if (f.ticked) await saveReadiness(row.roomId, f, zone);
        else await removeReadiness(row.roomId);
        return { roomId: row.roomId, text: null };
      } catch (err) {
        return { roomId: row.roomId, text: message(err) };
      }
    }),
  );
}

/** What Post one now does: a post to each ticked room, with what its row shows. Nothing is saved. The note is red unless
    the room says it queued one. */
export async function postRooms(
  rooms: readonly ReadinessRoom[],
  fields: Record<number, ReadinessFields>,
  zone: string,
): Promise<Record<number, RoomNote>> {
  const ticked = rooms.filter((room) => fields[room.row.roomId]?.ticked);
  const results = await Promise.all(
    ticked.map(async ({ row }) => {
      const text = await postReadiness(row.roomId, fields[row.roomId], zone);
      return [row.roomId, { text, refused: text !== 'Queued' }] as const;
    }),
  );

  return Object.fromEntries(results);
}

/** The rooms' rows, drawn from props alone: a tick and name, what the room carries, its fields where ticked, its note. */
export function ReadinessScheduleRooms({
  rooms,
  fields,
  notes,
  nameOf,
  zone,
  now,
  onChange,
}: {
  rooms: readonly ReadinessRoom[];
  fields: Record<number, ReadinessFields>;
  notes: Record<number, RoomNote>;
  nameOf: (key: string) => string;
  zone: string;
  now: Date;
  onChange: (roomId: number, next: ReadinessFields) => void;
}) {
  return (
    <ul className="hatch-report-schedule__rooms">
      {rooms.map((room) => {
        const { row } = room;
        const f = fields[row.roomId] ?? DEFAULT_READINESS_FIELDS;
        const label = roomLabel(row.channelName);
        const note = notes[row.roomId];
        const carriesId = `hatch-report-schedule-carries-${row.roomId}`;

        return (
          <li key={row.roomId} className="hatch-report-schedule__room">
            <label className="hatch-report-schedule__tick">
              <input
                type="checkbox"
                checked={f.ticked}
                aria-describedby={carriesId}
                onChange={(event) => onChange(row.roomId, { ...f, ticked: event.target.checked })}
              />
              <span className="hatch-report-schedule__name">{label}</span>
            </label>
            <p id={carriesId} className="hatch-report-schedule__carries text-muted">
              {readinessCarriesLine(row, nameOf)}
            </p>

            {f.ticked && (
              <ReadinessScheduleFields
                roomId={row.roomId}
                room={label}
                value={f}
                projects={room.projects}
                onChange={(next) => onChange(row.roomId, next)}
                zone={zone}
                now={now}
              />
            )}

            <p className={`hatch-report-schedule__note${note?.refused ? ' text-danger' : ' text-muted'}`} role="status">
              {note?.text}
            </p>
          </li>
        );
      })}
    </ul>
  );
}

/**
 * The dialog where an admin chooses which rooms get the page's readiness on a schedule, and posts one at once, without
 * leaving the page. Mounted only while open, so each opening reads the rooms afresh.
 *
 * It reads every project's areas, not only the page's scope, since a room may carry more than the scope. Either read
 * failing shows its message and no rows, so Save never writes a `leaveOut` made from areas it could not see.
 */
export function ReadinessScheduleForm({
  projects,
  isScoped,
  now,
  onClose,
}: {
  projects: Project[];
  isScoped: boolean;
  now: Date;
  onClose: () => void;
}) {
  const zone = useMemo(readerZone, []);
  const [load, setLoad] = useState<Load>({ kind: 'loading' });
  const [names, setNames] = useState<Record<string, string>>({});
  const [initial, setInitial] = useState<Record<number, ReadinessFields>>({});
  const [fields, setFields] = useState<Record<number, ReadinessFields>>({});
  const [notes, setNotes] = useState<Record<number, RoomNote>>({});
  const [busy, setBusy] = useState<'save' | 'post' | null>(null);

  const scopeIds = isScoped ? projects.map((project) => project.id) : undefined;
  const scopeKey = scopeIds?.join(',') ?? '';
  const nameOf = (key: string) => names[key] ?? projects.find((project) => project.key === key)?.name ?? key;

  useEffect(() => {
    let alive = true;
    setLoad({ kind: 'loading' });
    Promise.all([getReadinessSchedules(scopeIds), getReadiness()])
      .then(([rows, read]) => {
        if (!alive) return;
        const rooms = rows.map((row) => ({
          row,
          projects: read.projects.filter((project) => row.projects.includes(project.key)),
        }));
        const opened = Object.fromEntries(
          rooms.map((room) => [room.row.roomId, readinessFieldsFromRow(room.row, zone, room.projects)]),
        );
        setNames(Object.fromEntries(read.projects.map((project) => [project.key, project.name])));
        setInitial(opened);
        setFields(opened);
        setLoad({ kind: 'rooms', rooms });
      })
      .catch((err: unknown) => {
        if (alive) setLoad({ kind: 'error', message: message(err) });
      });

    return () => {
      alive = false;
    };
    // The scope's ids are read through `scopeKey`, so a new array of the same ids does not re-read.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [scopeKey, zone]);

  const rooms = load.kind === 'rooms' ? load.rooms : [];
  const ticked = rooms.filter((room) => fields[room.row.roomId]?.ticked);
  const sendable = roomsSendable(rooms, fields);

  function change(roomId: number, next: ReadinessFields) {
    setFields((all) => ({ ...all, [roomId]: next }));
  }

  async function save() {
    setBusy('save');
    setNotes({});
    const results = await saveRooms(rooms, initial, fields, zone);
    const refused = results.filter((result) => result.text !== null);
    if (refused.length === 0) {
      onClose();
      return;
    }

    // The dialog stays open. A room that was written is no longer a change, so a second press leaves it alone.
    const written = results.filter((result) => result.text === null).map((result) => result.roomId);
    setInitial((all) => ({ ...all, ...Object.fromEntries(written.map((id) => [id, fields[id]])) }));
    setNotes(Object.fromEntries(refused.map((result) => [result.roomId, { text: result.text ?? '', refused: true }])));
    setBusy(null);
  }

  async function postNow() {
    setBusy('post');
    setNotes({});
    setNotes(await postRooms(rooms, fields, zone));
    setBusy(null);
  }

  const none = load.kind === 'rooms' && rooms.length === 0;
  const working = busy !== null;
  const scope = readinessScopeSentence(projects, isScoped);

  return (
    <Modal
      open
      onClose={onClose}
      title="Post readiness to Slack"
      footer={
        <div className="hatch-form-actions hatch-report-schedule__actions">
          <Button onClick={onClose}>Cancel</Button>
          <Button disabled={working || ticked.length === 0 || !sendable} loading={busy === 'post'} onClick={() => void postNow()}>
            Post one now
          </Button>
          <Button
            variant="primary"
            disabled={working || load.kind !== 'rooms' || none || !sendable}
            loading={busy === 'save'}
            onClick={() => void save()}
          >
            Save
          </Button>
        </div>
      }
    >
      <div className="hatch-report-schedule">
        <p className="hatch-report-schedule__scope text-muted">
          <WithChatLink sentence={scope} />
        </p>

        {load.kind === 'loading' && <p className="text-muted">Reading the rooms…</p>}
        {load.kind === 'error' && <p className="text-danger">{load.message}</p>}
        {none && (
          <p>
            <WithChatLink sentence={NO_READINESS_ROOMS} />
          </p>
        )}

        {rooms.length > 0 && (
          <ReadinessScheduleRooms
            rooms={rooms}
            fields={fields}
            notes={notes}
            nameOf={nameOf}
            zone={zone}
            now={now}
            onChange={change}
          />
        )}

        <p className="hatch-report-schedule__foot text-muted">
          Times are in your own time zone. A room&apos;s other schedules and switches are untouched; this is a schedule of
          its own.
        </p>
      </div>
    </Modal>
  );
}

/**
 * The press in the Readiness page's heading, and, while open, the dialog it opens. Focus is put on the press before the
 * dialog opens, since WebKit does not focus a button on a click and the `Modal` returns focus to what held it.
 */
export function ReadinessScheduleButton({
  projects,
  isScoped,
  now,
}: {
  projects: Project[];
  isScoped: boolean;
  now: Date;
}) {
  const [open, setOpen] = useState(false);

  return (
    <>
      <Button
        variant="secondary"
        className="hatch-readiness-post"
        onClick={(event) => {
          event.currentTarget.focus();
          setOpen(true);
        }}
      >
        Post to Slack on a schedule…
      </Button>
      {open ? (
        <ReadinessScheduleForm projects={projects} isScoped={isScoped} now={now} onClose={() => setOpen(false)} />
      ) : (
        <Modal open={false} onClose={() => setOpen(false)} title="" />
      )}
    </>
  );
}
