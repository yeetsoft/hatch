import { useState } from 'react';
import { Button, Text } from '@hatch/ui';
import {
  DEFAULT_FLOW_FIELDS,
  FLOW_UNREAD,
  NEEDS_FLOW_PROJECT,
  NO_FLOW_SCHEDULE,
  flowChanged,
  flowFieldsFromRow,
  flowLine,
  type FlowFields,
} from '../lib/flowSchedule';
import { roomLabel, validTime } from '../lib/reportSchedule';
import type { ChatFlowScheduleRow } from '../types';
import { FlowScheduleFields } from './FlowScheduleFields';

/** Where a room's flow schedule read stands: asked for, refused, or read. A room with no schedule reads
    as `row: null`; a failed read is not that, and never says no flow report is scheduled. */
export type FlowScheduleState =
  | { kind: 'loading' }
  | { kind: 'failed' }
  | { kind: 'read'; row: ChatFlowScheduleRow | null };

/**
 * One room's flow report schedule on its card: a line saying what it is, the fields to change it, and
 * Post one now. It is separate from the progress report's schedule and from the card's switches on
 * purpose: a room holds one schedule of each, and saving one leaves the other as it was.
 *
 * Everything arrives as props, so it renders with no network. `onSave` and `onRemove` answer whether
 * the write was taken, and a taken write closes the editor; a refused one leaves it open, and the card
 * says why. `onPostNow` answers the sentence to show: "Queued", or why nothing was.
 */
export function RoomFlowSchedule({
  roomId,
  channelName,
  state,
  zone,
  now,
  carriesNone,
  saving,
  onSave,
  onRemove,
  onPostNow,
}: {
  roomId: number;
  channelName: string;
  state: FlowScheduleState;
  /** The reader's own time zone. */
  zone: string;
  now: Date;
  /** The room carries no project, so a flow report has nothing to say. */
  carriesNone: boolean;
  saving: boolean;
  onSave: (fields: FlowFields) => Promise<boolean>;
  onRemove: () => Promise<boolean>;
  /** Queues one flow report now, counting `everyHours`, and answers the sentence to show. */
  onPostNow: (everyHours: number) => Promise<string>;
}) {
  const room = roomLabel(channelName);
  const row = state.kind === 'read' ? state.row : null;
  const exists = row?.schedule != null;

  const [fields, setFields] = useState<FlowFields | null>(null);
  const [acting, setActing] = useState<'save' | 'remove' | 'post' | null>(null);
  const [answer, setAnswer] = useState<string | null>(null);

  function open() {
    setFields(flowFieldsFromRow(row, zone));
  }

  async function save() {
    if (!fields) return;
    // A schedule that did not change is not written, so it keeps the zone it was set in.
    if (!flowChanged(flowFieldsFromRow(row, zone), fields)) {
      setFields(null);
      return;
    }

    setActing('save');
    const taken = await onSave(fields);
    setActing(null);
    if (taken) setFields(null);
  }

  async function remove() {
    setActing('remove');
    const taken = await onRemove();
    setActing(null);
    if (taken) setFields(null);
  }

  async function post() {
    // The open fields' hours, else the saved schedule's, else the default.
    const hours = fields?.everyHours ?? row?.schedule?.everyHours ?? DEFAULT_FLOW_FIELDS.everyHours;
    setActing('post');
    setAnswer(null);
    const sentence = await onPostNow(hours);
    setActing(null);
    setAnswer(sentence);
  }

  let words: string;
  if (carriesNone) words = NEEDS_FLOW_PROJECT;
  else if (state.kind === 'loading') words = 'Reading the flow schedule…';
  else if (state.kind === 'failed') words = FLOW_UNREAD;
  else words = row?.schedule ? flowLine(row, zone, now) : NO_FLOW_SCHEDULE;

  const canAct = !carriesNone && state.kind === 'read';

  return (
    <div role="group" aria-label={`Flow report, ${room}`} className="hatch-chat-room__schedule">
      <div className="hatch-chat-room__schedule-line">
        <Text as="p" tone="muted" className="hatch-chat-room__schedule-words">
          {words}
        </Text>
        {fields === null && (carriesNone || state.kind === 'read') && (
          <Button
            disabled={!canAct}
            aria-label={`${exists ? 'Edit' : 'Schedule the flow report'}, the flow report schedule for ${room}`}
            onClick={open}
          >
            {exists ? 'Edit' : 'Schedule the flow report'}
          </Button>
        )}
      </div>

      {fields !== null && (
        <>
          <FlowScheduleFields roomId={roomId} room={room} value={fields} onChange={setFields} zone={zone} now={now} />
          <div className="hatch-chat-room__schedule-actions">
            <Button
              variant="primary"
              loading={acting === 'save'}
              disabled={saving || !validTime(fields.from)}
              aria-label={`Save, the flow report schedule for ${room}`}
              onClick={() => void save()}
            >
              Save
            </Button>
            {exists && (
              <Button
                variant="danger"
                loading={acting === 'remove'}
                disabled={saving}
                aria-label={`Remove schedule, the flow report for ${room}`}
                onClick={() => void remove()}
              >
                Remove schedule
              </Button>
            )}
            <Button
              disabled={saving}
              aria-label={`Cancel, the flow report schedule for ${room}`}
              onClick={() => setFields(null)}
            >
              Cancel
            </Button>
          </div>
        </>
      )}

      {canAct && (
        <div className="hatch-chat-room__schedule-actions">
          <Button
            loading={acting === 'post'}
            disabled={acting === 'post'}
            aria-label={`Post one now, the flow report for ${room}`}
            onClick={() => void post()}
          >
            Post one now
          </Button>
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
