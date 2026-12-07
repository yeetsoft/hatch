import { useEffect, useRef, useState, type FormEvent } from 'react';
import { keep } from '../keep';
import { NAME_MOST, suggestedName } from '../keep/meeting';
import { isPlainClick } from '../lib/plainClick';
import { meetingPath } from '../lib/route';
import { useMeeting } from '../lib/useMeeting';
import { go } from '../lib/useRoute';
import { Sheet } from './Sheet';

/** What is said where a meeting could not be started. */
export const NOT_STARTED = 'Peck could not start the meeting. Try again.';

/** The banner of a meeting running on this phone, wherever the person is: its name, and the way back to it. */
export function MeetingBanner({ name, list }: { name: string; list: string }) {
  const href = meetingPath(list);
  return (
    <div className="peck-meeting-banner">
      <p className="peck-meeting-banner-text">
        <span className="peck-meeting-banner-label">Meeting running</span>
        <span className="peck-meeting-banner-name">{name}</span>
      </p>
      <a
        className="peck-button peck-meeting-banner-button"
        href={href}
        aria-label={`Back to the meeting ${name}`}
        onClick={(event) => {
          if (!isPlainClick(event)) return;
          event.preventDefault();
          go(href);
        }}
      >
        Back to it
      </a>
    </div>
  );
}

/**
 * The sheet behind "Start a meeting": the meeting's name, offered as the
 * list's name and today's date, and a Start button. A blank name is not
 * started. Where a meeting is running, `replace` is set and Start ends that one.
 */
export function StartSheet({ initial, replacing, failed, onStart, onClose }: { initial: string; replacing: boolean; failed: boolean; onStart: (name: string) => void; onClose: () => void }) {
  const [name, setName] = useState(initial);
  const first = useRef<HTMLInputElement>(null);
  // The dialog opens with the focus on Close; this runs after `Sheet`'s own effect, being its parent's.
  useEffect(() => {
    first.current?.focus();
    first.current?.select();
  }, []);
  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (name.trim() !== '') onStart(name);
  };
  return (
    <Sheet title="Start a meeting" onClose={onClose}>
      <form className="peck-form" onSubmit={submit} noValidate>
        <label className="peck-field">
          <span className="peck-field-label">Name</span>
          <input ref={first} className="peck-input" type="text" name="meeting" autoComplete="off" maxLength={NAME_MOST} value={name} onChange={(event) => setName(event.target.value)} />
        </label>
        {failed && (
          <p role="alert" className="peck-field-error">
            {NOT_STARTED}
          </p>
        )}
        <div className="peck-sheet-actions">
          <button type="submit" className="peck-button" disabled={name.trim() === ''}>
            {replacing ? 'End it and start' : 'Start'}
          </button>
        </div>
      </form>
    </Sheet>
  );
}

/** Asks whether to end the meeting running to start another: only one runs at a time. */
export function ReplaceSheet({ name, onEnd, onClose }: { name: string; onEnd: () => void; onClose: () => void }) {
  return (
    <Sheet title="A meeting is running" onClose={onClose}>
      <p>{`${name} is still running. Starting another ends it. Its todos stay in the inbox.`}</p>
      <div className="peck-sheet-actions">
        <button type="button" className="peck-button" onClick={onEnd}>
          End it and start
        </button>
        <button type="button" className="peck-button peck-button--quiet" onClick={onClose}>
          Keep it going
        </button>
      </div>
    </Sheet>
  );
}

/**
 * Above a list's inbox banner: the banner of the meeting running on this phone,
 * if one is, on whichever list it is; and "Start a meeting", which asks for a
 * name and opens the meeting. A meeting already running is asked about first.
 */
export function MeetingEntry({ listKey, listName }: { listKey: string; listName: string }) {
  const running = useMeeting();
  const [step, setStep] = useState<'closed' | 'replace' | 'name'>('closed');
  const [failed, setFailed] = useState(false);
  const meeting = running.ready ? running.meeting : undefined;

  const close = () => {
    setStep('closed');
    setFailed(false);
  };

  const start = async (name: string) => {
    setFailed(false);
    try {
      await keep.startMeeting(listKey, name, { replace: meeting !== undefined });
    } catch {
      setFailed(true);
      return;
    }
    setStep('closed');
    go(meetingPath(listKey));
  };

  return (
    <>
      {meeting && <MeetingBanner name={meeting.name} list={meeting.list} />}
      <p className="peck-meeting-start">
        <button type="button" className="peck-button peck-button--quiet" onClick={() => setStep(meeting ? 'replace' : 'name')}>
          Start a meeting
        </button>
      </p>
      {step === 'replace' && meeting && <ReplaceSheet name={meeting.name} onClose={close} onEnd={() => setStep('name')} />}
      {step === 'name' && <StartSheet initial={suggestedName(listName, new Date())} replacing={meeting !== undefined} failed={failed} onStart={(name) => void start(name)} onClose={close} />}
    </>
  );
}
