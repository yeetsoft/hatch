import { useState } from 'react';
import { Button, Text } from '@hatch/ui';
import {
  DEFAULT_FIELDS,
  NEEDS_PROJECT,
  SCHEDULE_UNREAD,
  lastPostLine,
  roomLabel,
  rowChanged,
  rowFromRoom,
  rowValid,
  scheduleLine,
  NO_SCHEDULE,
  type RowFields,
} from '../lib/reportSchedule';
import type { ChatReportScheduleRow } from '../types';
import { ReportScheduleFields } from './ReportScheduleFields';

/** Where a room's schedule read stands: asked for, refused, or read. A room with no schedule reads as
    `row: null`; a failed read is not that, and never says no report is scheduled. */
export type ScheduleState =
  | { kind: 'loading' }
  | { kind: 'failed' }
  | { kind: 'read'; row: ChatReportScheduleRow | null };

/**
 * One room's report schedule on its card: a line saying what it is, where it was last posted, and the
 * fields to change it. It is separate from the card's switches on purpose: a schedule has a day and a
 * time, and posts whatever the switches say.
 *
 * Everything arrives as props, so it renders with no network. The fields are the ones the report's
 * dialog draws; this adds only Save, Remove schedule and Cancel. `onSave` and `onRemove` answer whether
 * the write was taken, and a taken write closes the editor; a refused one leaves it open, and the card
 * says why.
 */
export function RoomSchedule({
  roomId,
  channelName,
  state,
  zone,
  now,
  carriesNone,
  saving,
  onSave,
  onRemove,
}: {
  roomId: number;
  channelName: string;
  state: ScheduleState;
  /** The reader's own time zone. */
  zone: string;
  now: Date;
  /** The room carries no project, so it has no row and a report has nothing to say. */
  carriesNone: boolean;
  saving: boolean;
  onSave: (fields: RowFields) => Promise<boolean>;
  onRemove: () => Promise<boolean>;
}) {
  const room = roomLabel(channelName);
  const row = state.kind === 'read' ? state.row : null;
  const exists = row?.schedule != null;

  const [fields, setFields] = useState<RowFields | null>(null);
  const [acting, setActing] = useState<'save' | 'remove' | null>(null);

  function open() {
    setFields(row && exists ? rowFromRoom(row, zone) : { ...DEFAULT_FIELDS, ticked: true });
  }

  async function save() {
    if (!fields) return;
    const initial = row && exists ? rowFromRoom(row, zone) : { ...DEFAULT_FIELDS };
    // A row that did not change is not written, so a schedule keeps the zone it was set in.
    if (!rowChanged(initial, fields)) {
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

  let words: string;
  if (carriesNone) words = NEEDS_PROJECT;
  else if (state.kind === 'loading') words = 'Reading the report schedule…';
  else if (state.kind === 'failed') words = SCHEDULE_UNREAD;
  else words = row?.schedule ? scheduleLine(row, zone, now) : NO_SCHEDULE;

  const last = state.kind === 'read' && row?.lastPost ? lastPostLine(row.lastPost, zone, now) : null;
  const canAct = !carriesNone && state.kind === 'read';

  return (
    <div role="group" aria-label={`Progress report, ${room}`} className="hatch-chat-room__schedule">
      <div className="hatch-chat-room__schedule-line">
        <Text as="p" tone="muted" className="hatch-chat-room__schedule-words">
          {words}
          {last && ` ${last}`}
        </Text>
        {fields === null && (carriesNone || state.kind === 'read') && (
          <Button
            disabled={!canAct}
            aria-label={`${exists ? 'Edit' : 'Schedule the report'}, the progress report schedule for ${room}`}
            onClick={open}
          >
            {exists ? 'Edit' : 'Schedule the report'}
          </Button>
        )}
      </div>

      {fields !== null && (
        <>
          <ReportScheduleFields
            roomId={roomId}
            room={room}
            value={fields}
            onChange={setFields}
            zone={zone}
            now={now}
          />
          <div className="hatch-chat-room__schedule-actions">
            <Button
              variant="primary"
              loading={acting === 'save'}
              disabled={saving || !rowValid(fields)}
              aria-label={`Save, the progress report schedule for ${room}`}
              onClick={() => void save()}
            >
              Save
            </Button>
            {exists && (
              <Button
                variant="danger"
                loading={acting === 'remove'}
                disabled={saving}
                aria-label={`Remove schedule, the progress report for ${room}`}
                onClick={() => void remove()}
              >
                Remove schedule
              </Button>
            )}
            <Button
              disabled={saving}
              aria-label={`Cancel, the progress report schedule for ${room}`}
              onClick={() => setFields(null)}
            >
              Cancel
            </Button>
          </div>
        </>
      )}
    </div>
  );
}
