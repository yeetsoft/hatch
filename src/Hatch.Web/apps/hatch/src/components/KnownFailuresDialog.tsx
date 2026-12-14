import { useCallback, useEffect, useState } from 'react';
import { Badge, Button, Field, Modal } from '@hatch/ui';
import { getKnownFailures, recordKnownFailure, retireKnownFailure } from '../api/client';
import { agoPhrase } from '../lib/claim';
import { message } from '../lib/errors';
import {
  activeOf,
  canRecord,
  countOf,
  EVIDENCE_MAX,
  isStale,
  lengthOf,
  NAME_MAX,
  NOTE_MAX,
  retiredOf,
  SUMMARY_MAX,
  WHERE_MAX,
} from '../lib/knownFailures';
import type { KnownFailure, Project } from '../types';

/**
 * The dialog where a person reads a project's known pre-existing failures,
 * retires one, and records one. Open while `project` is not null.
 *
 * Self-fetching, as ReportNoteDialog is: `Modal` draws nothing while closed, so
 * each opening starts from a fresh read. It reads every record once (active and
 * retired) and splits them here, so "Show retired" is a tick with no second read.
 * A refusal leaves the dialog mounted, so the words stay and the server's own
 * sentence is shown. Retire and Record call `onChanged` so the page's counts are
 * read again.
 */
export function KnownFailuresDialog({
  project,
  onClose,
  onChanged,
}: {
  project: Project | null;
  onClose: () => void;
  onChanged: () => void;
}) {
  return (
    <Modal open={project !== null} onClose={onClose} title={`Known failures in ${project?.key ?? ''}`}>
      {project && <KnownFailuresForm project={project} onClose={onClose} onChanged={onChanged} />}
    </Modal>
  );
}

/** The list, the retire box and the record form, holding the words. Its own
    component so they go with the dialog's contents when it closes. */
export function KnownFailuresForm({
  project,
  onClose,
  onChanged,
}: {
  project: Project;
  onClose: () => void;
  onChanged: () => void;
}) {
  const [failures, setFailures] = useState<KnownFailure[] | null>(null);
  const [now, setNow] = useState(() => new Date());
  const [showRetired, setShowRetired] = useState(false);
  const [retiring, setRetiring] = useState<number | null>(null);
  const [retireNote, setRetireNote] = useState('');
  const [retireBusy, setRetireBusy] = useState(false);
  const [name, setName] = useState('');
  const [summary, setSummary] = useState('');
  const [where, setWhere] = useState('');
  const [evidence, setEvidence] = useState('');
  const [recording, setRecording] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const projectId = project.id;

  const read = useCallback(async () => {
    const all = await getKnownFailures(projectId, 'all');
    setFailures(all);
    setNow(new Date());
  }, [projectId]);

  useEffect(() => {
    let alive = true;
    setFailures(null);
    setError(null);
    getKnownFailures(projectId, 'all')
      .then((all) => {
        if (!alive) return;
        setFailures(all);
        setNow(new Date());
      })
      .catch((err: unknown) => {
        if (alive) setError(message(err));
      });

    return () => {
      alive = false;
    };
  }, [projectId]);

  async function retire(failure: KnownFailure) {
    setRetireBusy(true);
    setError(null);
    try {
      const note = retireNote.trim();
      await retireKnownFailure(projectId, failure.id, note === '' ? null : note);
      setRetiring(null);
      setRetireNote('');
      await read();
      onChanged();
    } catch (err) {
      /* The box stays and so do the words. */
      setError(message(err));
    } finally {
      setRetireBusy(false);
    }
  }

  const input = { name, summary, where: where.trim() === '' ? null : where, evidence };

  async function record() {
    setRecording(true);
    setError(null);
    try {
      await recordKnownFailure(projectId, input);
      setName('');
      setSummary('');
      setWhere('');
      setEvidence('');
      await read();
      onChanged();
    } catch (err) {
      /* The dialog stays and so do the words. */
      setError(message(err));
    } finally {
      setRecording(false);
    }
  }

  const retiredCount = failures ? retiredOf(failures).length : 0;
  const bound = (text: string, max: number, what: string) =>
    lengthOf(text) > max ? `${what} is at most ${max} characters.` : undefined;

  return (
    <div className="hatch-known-failures">
      {failures === null && error === null && <p className="text-muted">Reading the failures.</p>}

      {failures !== null && (
        <>
          <label className="hatch-known-failures__toggle">
            <input type="checkbox" checked={showRetired} onChange={(e) => setShowRetired(e.target.checked)} />
            Show retired ({retiredCount})
          </label>
          <KnownFailuresList
            failures={failures}
            showRetired={showRetired}
            now={now}
            retiring={retiring}
            retireNote={retireNote}
            busy={retireBusy}
            onRetire={(failure) => {
              setRetiring(failure.id);
              setRetireNote('');
            }}
            onRetireNote={setRetireNote}
            onConfirmRetire={(failure) => void retire(failure)}
            onLeave={() => setRetiring(null)}
          />
        </>
      )}

      <h3 className="hatch-known-failures__heading">Record a failure</h3>
      <Field
        label="Name"
        hint="A name already active is re-confirmed, not recorded twice."
        error={bound(name, NAME_MAX, 'A name')}
      >
        <input value={name} onChange={(e) => setName(e.target.value)} />
      </Field>
      <Field label="Where" hint={`Optional. ${countOf(where, WHERE_MAX)}`} error={bound(where, WHERE_MAX, 'Where')}>
        <input value={where} onChange={(e) => setWhere(e.target.value)} />
      </Field>
      <Field label="Summary" hint={countOf(summary, SUMMARY_MAX)} error={bound(summary, SUMMARY_MAX, 'A summary')}>
        <textarea rows={3} value={summary} onChange={(e) => setSummary(e.target.value)} />
      </Field>
      <Field label="Evidence" hint={countOf(evidence, EVIDENCE_MAX)} error={bound(evidence, EVIDENCE_MAX, 'Evidence')}>
        <textarea rows={2} value={evidence} onChange={(e) => setEvidence(e.target.value)} />
      </Field>

      {error && <p className="text-danger">{error}</p>}

      <div className="hatch-form-actions">
        <Button onClick={onClose}>Close</Button>
        <Button variant="primary" loading={recording} disabled={recording || !canRecord(input)} onClick={() => void record()}>
          Record
        </Button>
      </div>
    </div>
  );
}

/**
 * The records themselves. Presentational, so a static render can test it: the
 * active ones, newest confirmed first as the route sends them, and the retired
 * ones after them where `showRetired` is set. Plain text throughout.
 */
export function KnownFailuresList({
  failures,
  showRetired,
  now,
  retiring,
  retireNote = '',
  busy = false,
  onRetire = () => {},
  onRetireNote = () => {},
  onConfirmRetire = () => {},
  onLeave = () => {},
}: {
  failures: KnownFailure[];
  showRetired: boolean;
  now: Date;
  /** The id of the failure whose retire box is open, or null. */
  retiring: number | null;
  retireNote?: string;
  busy?: boolean;
  onRetire?: (failure: KnownFailure) => void;
  onRetireNote?: (note: string) => void;
  onConfirmRetire?: (failure: KnownFailure) => void;
  onLeave?: () => void;
}) {
  const shown = [...activeOf(failures), ...(showRetired ? retiredOf(failures) : [])];

  if (shown.length === 0) return <p className="text-muted">No known failures.</p>;

  return (
    <ul className="hatch-known-failures__list">
      {shown.map((failure) => {
        const retired = failure.retiredAt !== null;

        return (
          <li key={failure.id} className="hatch-known-failures__item">
            <div className="hatch-known-failures__head">
              <code>{failure.name}</code>
              {failure.where && <span className="text-muted">{failure.where}</span>}
              {isStale(failure, now) && <Badge tone="warn">Possibly stale</Badge>}
              {retired && <Badge>Retired</Badge>}
            </div>
            <p className="hatch-known-failures__text">{failure.summary}</p>
            <p className="hatch-known-failures__text text-muted">{failure.evidence}</p>
            <p className="hatch-known-failures__foot text-muted">
              Confirmed by {failure.confirmedBy}, {agoPhrase(failure.confirmedAt, now)}
            </p>

            {retired ? (
              <p className="hatch-known-failures__foot text-muted">
                Retired by {failure.retiredBy}, {agoPhrase(failure.retiredAt, now)}
                {failure.retiredNote ? `: ${failure.retiredNote}` : ''}
              </p>
            ) : retiring === failure.id ? (
              <div className="hatch-known-failures__retire">
                <Field label="Note" hint={`Optional. ${countOf(retireNote, NOTE_MAX)}`} error={lengthOf(retireNote) > NOTE_MAX ? `A note is at most ${NOTE_MAX} characters.` : undefined}>
                  <textarea rows={2} value={retireNote} onChange={(e) => onRetireNote(e.target.value)} />
                </Field>
                <div className="hatch-form-actions">
                  <Button onClick={onLeave}>Leave it</Button>
                  <Button
                    variant="danger"
                    loading={busy}
                    disabled={busy || lengthOf(retireNote) > NOTE_MAX}
                    onClick={() => onConfirmRetire(failure)}
                  >
                    Retire
                  </Button>
                </div>
              </div>
            ) : (
              <div className="hatch-known-failures__actions">
                <Button onClick={() => onRetire(failure)}>Retire</Button>
              </div>
            )}
          </li>
        );
      })}
    </ul>
  );
}
