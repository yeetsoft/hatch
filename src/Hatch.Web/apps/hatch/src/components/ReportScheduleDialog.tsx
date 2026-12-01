import { useEffect, useMemo, useState } from 'react';
import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { Button, Modal } from '@hatch/ui';
import { deleteReportSchedule, getReportSchedules, postReportNow, putReportSchedule } from '../api/client';
import { message } from '../lib/errors';
import {
  NO_ROOMS,
  carriesLine,
  postedSentence,
  readerZone,
  roomLabel,
  rowChanged,
  rowFromRoom,
  rowValid,
  scopeSentence,
  DEFAULT_FIELDS,
  type ChatScreenSentence,
  type RowFields,
} from '../lib/reportSchedule';
import type { ChatReportScheduleRow, Project } from '../types';
import { ReportScheduleFields } from './ReportScheduleFields';

/** What a room says under its row: a sentence, and whether it is good news. */
interface RoomNote {
  text: string;
  refused: boolean;
}

type Load = { kind: 'loading' } | { kind: 'error'; message: string } | { kind: 'rows'; rows: ChatReportScheduleRow[] };

/** A sentence with a link to the Chat screen where its words "Chat screen" are. */
function WithChatLink({ sentence }: { sentence: ChatScreenSentence }): ReactNode {
  return (
    <>
      {sentence.lead}
      <Link to="/chat">Chat screen</Link>
      {sentence.tail}
    </>
  );
}

/**
 * The dialog where a person chooses which rooms get the report on a schedule, and posts one at once,
 * without leaving the page. Drawn only for a person who may set a schedule.
 *
 * `Modal` draws nothing while closed, and the form inside is mounted only while it is open, so each
 * opening reads the rooms afresh. It is self-fetching, as `ReportNoteDialog` is.
 */
export function ReportScheduleDialog({
  open,
  projects,
  isScoped,
  now,
  onClose,
}: {
  open: boolean;
  /** The projects the tab is narrowed to, or every project where it is not. */
  projects: Project[];
  isScoped: boolean;
  now: Date;
  onClose: () => void;
}) {
  if (!open) return null;

  return <ReportScheduleForm projects={projects} isScoped={isScoped} now={now} onClose={onClose} />;
}

/**
 * The dialog's contents: a row for every room that carries a project in the tab's scope, from
 * `GET /api/chat/report-schedules`. Save writes only the rows that changed; Post one now saves nothing.
 */
export function ReportScheduleForm({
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
  const [initial, setInitial] = useState<Record<number, RowFields>>({});
  const [fields, setFields] = useState<Record<number, RowFields>>({});
  const [notes, setNotes] = useState<Record<number, RoomNote>>({});
  const [busy, setBusy] = useState<'save' | 'post' | null>(null);

  const scopeIds = isScoped ? projects.map((project) => project.id) : undefined;
  const scopeKey = scopeIds?.join(',') ?? '';
  const nameOf = (key: string) => projects.find((project) => project.key === key)?.name ?? key;

  useEffect(() => {
    let alive = true;
    setLoad({ kind: 'loading' });
    getReportSchedules(scopeIds)
      .then((rows) => {
        if (!alive) return;
        const opened = Object.fromEntries(rows.map((row) => [row.roomId, rowFromRoom(row, zone)]));
        setInitial(opened);
        setFields(opened);
        setLoad({ kind: 'rows', rows });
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

  const rows = load.kind === 'rows' ? load.rows : [];
  const ticked = rows.filter((row) => fields[row.roomId]?.ticked);
  const sendable = ticked.every((row) => rowValid(fields[row.roomId]));

  function change(roomId: number, next: RowFields) {
    setFields((all) => ({ ...all, [roomId]: next }));
  }

  /** Each room whose row changed is written: a ticked room is set, and an unticked one that had a
      schedule loses it. A row that did not change is not written. */
  async function save() {
    const changed = rows.filter((row) => rowChanged(initial[row.roomId], fields[row.roomId]));
    setBusy('save');
    setNotes({});

    const results = await Promise.all(
      changed.map(async (row) => {
        const f = fields[row.roomId];
        try {
          if (f.ticked) {
            await putReportSchedule(row.roomId, {
              every: f.every,
              weekday: f.weekday,
              at: f.at,
              timeZone: zone,
              writtenFor: f.writtenFor,
              attachPdf: f.attachPdf,
            });
          } else {
            await deleteReportSchedule(row.roomId);
          }
          return { roomId: row.roomId, text: null };
        } catch (err) {
          return { roomId: row.roomId, text: message(err) };
        }
      }),
    );

    const refused = results.filter((result) => result.text !== null);
    if (refused.length === 0) {
      onClose();
      return;
    }

    // The dialog stays open. A room that was written is no longer a change, so a second press leaves it alone.
    const written = results.filter((result) => result.text === null).map((result) => result.roomId);
    setInitial((all) => ({ ...all, ...Object.fromEntries(written.map((id) => [id, fields[id]])) }));
    setNotes(
      Object.fromEntries(refused.map((result) => [result.roomId, { text: result.text ?? '', refused: true }])),
    );
    setBusy(null);
  }

  /** A report to each ticked room, with what its row shows, saved or not. Nothing is saved. */
  async function postNow() {
    setBusy('post');
    setNotes({});

    const results = await Promise.all(
      ticked.map(async (row) => {
        const f = fields[row.roomId];
        try {
          const answer = await postReportNow(row.roomId, {
            writtenFor: f.writtenFor,
            every: f.every,
            timeZone: zone,
            attachPdf: f.attachPdf,
          });
          return { roomId: row.roomId, note: { text: postedSentence(answer), refused: !answer.queued } };
        } catch (err) {
          return { roomId: row.roomId, note: { text: message(err), refused: true } };
        }
      }),
    );

    setNotes(Object.fromEntries(results.map((result) => [result.roomId, result.note])));
    setBusy(null);
  }

  const none = load.kind === 'rows' && rows.length === 0;
  const working = busy !== null;

  return (
    <Modal
      open
      onClose={onClose}
      title="Post this report to Slack"
      footer={
        <div className="hatch-form-actions hatch-report-schedule__actions">
          <Button onClick={onClose}>Cancel</Button>
          <Button disabled={working || ticked.length === 0 || !sendable} loading={busy === 'post'} onClick={() => void postNow()}>
            Post one now
          </Button>
          <Button
            variant="primary"
            disabled={working || load.kind !== 'rows' || none || !sendable}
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
          <WithChatLink sentence={scopeSentence(projects, isScoped)} />
        </p>

        {load.kind === 'loading' && <p className="text-muted">Reading the rooms…</p>}
        {load.kind === 'error' && <p className="text-danger">{load.message}</p>}
        {none && (
          <p>
            <WithChatLink sentence={NO_ROOMS} />
          </p>
        )}

        {rows.length > 0 && (
          <ul className="hatch-report-schedule__rooms">
            {rows.map((row) => {
              const f = fields[row.roomId] ?? DEFAULT_FIELDS;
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
                      onChange={(event) => change(row.roomId, { ...f, ticked: event.target.checked })}
                    />
                    <span className="hatch-report-schedule__name">{label}</span>
                  </label>
                  <p id={carriesId} className="hatch-report-schedule__carries text-muted">
                    {carriesLine(row, nameOf)}
                  </p>

                  {f.ticked && (
                    <ReportScheduleFields
                      roomId={row.roomId}
                      room={label}
                      value={f}
                      onChange={(next) => change(row.roomId, next)}
                      zone={zone}
                      now={now}
                    />
                  )}

                  <p
                    className={`hatch-report-schedule__note${note?.refused ? ' text-danger' : ' text-muted'}`}
                    role="status"
                  >
                    {note?.text}
                  </p>
                </li>
              );
            })}
          </ul>
        )}

        <p className="hatch-report-schedule__foot text-muted">
          Times are in your own time zone. A room&apos;s Changelog, Questions and Problems switches are untouched;
          this is a schedule of its own.
        </p>
      </div>
    </Modal>
  );
}
