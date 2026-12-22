import { useState } from 'react';
import { Button, Text } from '@hatch/ui';
import {
  AREAS_UNREAD,
  DEFAULT_READINESS_FIELDS,
  NEEDS_READINESS_PROJECT,
  NO_READINESS_SCHEDULE,
  READINESS_READING,
  READINESS_UNREAD,
  nothingTicked,
  readinessChanged,
  readinessFieldsFromRow,
  readinessLine,
  type ReadinessFields,
} from '../lib/readinessSchedule';
import { roomLabel, validTime } from '../lib/reportSchedule';
import type { ChatReadinessScheduleRow, ReadinessProject } from '../types';
import { ReadinessScheduleFields } from './ReadinessScheduleFields';

/** Where a room's readiness schedule read stands: asked for, refused, or read. A room with no schedule reads
    as `row: null`; a failed read is not that, and never says no readiness post is scheduled. */
export type ReadinessScheduleState =
  | { kind: 'loading' }
  | { kind: 'failed' }
  | { kind: 'read'; row: ChatReadinessScheduleRow | null };

/**
 * One room's readiness schedule on its card: a line saying what it is, the fields to change it, and Post one now.
 * It is separate from the progress and flow schedules and from the card's switches on purpose: a room holds one
 * schedule of each, and saving one leaves the others as they were.
 *
 * Everything arrives as props, so it renders with no network. `areas` answers the areas of the projects the room
 * carries: it is asked when the editor opens, and where it fails the editor does not, so a save can never send an empty
 * list of areas left out by accident. `onSave` and `onRemove` answer whether the write was taken, and a taken write
 * closes the editor; a refused one leaves it open, and the card says why. `onPostNow` answers the sentence to show:
 * "Queued", or why nothing was.
 */
export function RoomReadinessSchedule({
  roomId,
  channelName,
  state,
  zone,
  now,
  carriesNone,
  saving,
  areas,
  onSave,
  onRemove,
  onPostNow,
}: {
  roomId: number;
  channelName: string;
  state: ReadinessScheduleState;
  /** The reader's own time zone. */
  zone: string;
  now: Date;
  /** The room carries no project, so a readiness post has nothing to say. */
  carriesNone: boolean;
  saving: boolean;
  areas: () => Promise<ReadinessProject[]>;
  onSave: (fields: ReadinessFields) => Promise<boolean>;
  onRemove: () => Promise<boolean>;
  /** Queues one readiness post now with these fields, and answers the sentence to show. */
  onPostNow: (fields: ReadinessFields) => Promise<string>;
}) {
  const room = roomLabel(channelName);
  const row = state.kind === 'read' ? state.row : null;
  const exists = row?.schedule != null;

  const [fields, setFields] = useState<ReadinessFields | null>(null);
  // What the editor opened on, and the projects whose areas it shows.
  const [opened, setOpened] = useState<{ initial: ReadinessFields; projects: ReadinessProject[] } | null>(null);
  const [acting, setActing] = useState<'open' | 'save' | 'remove' | 'post' | null>(null);
  const [answer, setAnswer] = useState<string | null>(null);

  async function open() {
    setActing('open');
    setAnswer(null);
    try {
      const projects = await areas();
      const initial = readinessFieldsFromRow(row, zone, projects);
      setOpened({ initial, projects });
      setFields({ ...initial, ticked: true });
    } catch {
      // The editor stays shut: opened without the areas, a save would write an empty list of areas left out.
      setAnswer(AREAS_UNREAD);
    } finally {
      setActing(null);
    }
  }

  function close() {
    setFields(null);
    setOpened(null);
  }

  async function save() {
    if (!fields || !opened) return;
    // A schedule that did not change is not written, so it keeps the zone it was set in.
    if (!readinessChanged(opened.initial, fields)) {
      close();
      return;
    }

    setActing('save');
    const taken = await onSave(fields);
    setActing(null);
    if (taken) close();
  }

  async function remove() {
    setActing('remove');
    const taken = await onRemove();
    setActing(null);
    if (taken) close();
  }

  async function post() {
    setActing('post');
    setAnswer(null);

    // The open fields, else the saved schedule's, else the defaults: Client, every 2 weeks, every area.
    let using: ReadinessFields = DEFAULT_READINESS_FIELDS;
    if (fields) {
      using = fields;
    } else if (row?.schedule) {
      try {
        // Asked first, so an area the room no longer carries is dropped rather than sent.
        using = readinessFieldsFromRow(row, zone, await areas());
      } catch {
        setActing(null);
        setAnswer(AREAS_UNREAD);
        return;
      }
    }

    const sentence = await onPostNow(using);
    setActing(null);
    setAnswer(sentence);
  }

  let words: string;
  if (carriesNone) words = NEEDS_READINESS_PROJECT;
  else if (state.kind === 'loading') words = READINESS_READING;
  else if (state.kind === 'failed') words = READINESS_UNREAD;
  else words = row?.schedule ? readinessLine(row, zone, now) : NO_READINESS_SCHEDULE;

  const canAct = !carriesNone && state.kind === 'read';
  const blank = fields !== null && opened !== null && nothingTicked(opened.projects, fields.leaveOut);

  return (
    <div role="group" aria-label={`Readiness, ${room}`} className="hatch-chat-room__schedule">
      <div className="hatch-chat-room__schedule-line">
        <Text as="p" tone="muted" className="hatch-chat-room__schedule-words">
          {words}
        </Text>
        {fields === null && (carriesNone || state.kind === 'read') && (
          <Button
            loading={acting === 'open'}
            disabled={!canAct || acting === 'open'}
            aria-label={`${exists ? 'Edit' : 'Schedule readiness'}, the readiness schedule for ${room}`}
            onClick={() => void open()}
          >
            {exists ? 'Edit' : 'Schedule readiness'}
          </Button>
        )}
      </div>

      {fields !== null && opened !== null && (
        <>
          <ReadinessScheduleFields
            roomId={roomId}
            room={room}
            value={fields}
            projects={opened.projects}
            onChange={setFields}
            zone={zone}
            now={now}
          />
          <div className="hatch-chat-room__schedule-actions">
            <Button
              variant="primary"
              loading={acting === 'save'}
              disabled={saving || !validTime(fields.at) || blank}
              aria-label={`Save, the readiness schedule for ${room}`}
              onClick={() => void save()}
            >
              Save
            </Button>
            {exists && (
              <Button
                variant="danger"
                loading={acting === 'remove'}
                disabled={saving}
                aria-label={`Remove schedule, the readiness schedule for ${room}`}
                onClick={() => void remove()}
              >
                Remove schedule
              </Button>
            )}
            <Button disabled={saving} aria-label={`Cancel, the readiness schedule for ${room}`} onClick={close}>
              Cancel
            </Button>
          </div>
        </>
      )}

      {(canAct || answer) && (
        <div className="hatch-chat-room__schedule-actions">
          {canAct && (
            <Button
              loading={acting === 'post'}
              disabled={acting === 'post' || blank}
              aria-label={`Post one now, the readiness post for ${room}`}
              onClick={() => void post()}
            >
              Post one now
            </Button>
          )}
          {answer && (
            <Text as="p" tone="muted" role="status" className="hatch-chat-room__schedule-words">
              {answer}
            </Text>
          )}
        </div>
      )}
    </div>
  );
}
