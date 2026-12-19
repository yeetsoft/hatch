import { useCallback, useState } from 'react';
import type { ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { Button, Field, Modal } from '@hatch/ui';
import { getProjectCapabilities } from '../api/client';
import { NAME_MAX, draftOk, removeSentence } from '../lib/capabilityEdit';
import {
  levelChoices,
  levelLabel,
  meansOf,
  unplaced,
  writeAddHere,
  writeEditHere,
  writePlace,
  writeRemoveHere,
  writeTakeOut,
} from '../lib/readinessCapabilities';
import { stageOf } from '../lib/trl';
import { useLoaded } from '../lib/useLoaded';
import type { Capability, ReadinessArea, ReadinessCapability, ReadinessLevel } from '../types';

/** What reads the page again once a write has gone through. It may be async. */
export type Changed = () => Promise<void> | void;

/** The value a select holds before anything is chosen. */
const NONE = '';

/** A write in flight and what the server said against it. A refusal is shown where the form is and leaves every
    field as typed; a write that goes through reads the page again before anything is closed. */
export function useWrite(onWritten: () => Promise<void>) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function run(write: () => Promise<string | null>) {
    setBusy(true);
    setError(null);
    try {
      const refusal = await write();
      if (refusal !== null) {
        setError(refusal);
        return;
      }
      await onWritten();
    } finally {
      setBusy(false);
    }
  }

  return { busy, error, run };
}

/** Where a form stands: a group that Escape cancels, as the ambition's own forms are. */
export function FormGroup({ label, onCancel, children }: { label: string; onCancel: () => void; children: ReactNode }) {
  return (
    <div
      className="hatch-readiness-cap-form"
      role="group"
      aria-label={label}
      onKeyDown={(e) => {
        if (e.key === 'Escape') {
          e.stopPropagation();
          onCancel();
        }
      }}
    >
      {children}
    </div>
  );
}

export function Refusal({ error }: { error: string | null }) {
  if (error === null) return null;

  return (
    <p className="text-danger" role="alert">
      {error}
    </p>
  );
}

/** The level select and, under it, what the chosen level is in the scale's own words. */
export function LevelField({
  levels,
  value,
  of,
  disabled,
  autoFocus = false,
  onChange,
}: {
  levels: readonly ReadinessLevel[];
  value: string;
  /** The area or capability the select is about, for its name. */
  of: string;
  disabled: boolean;
  autoFocus?: boolean;
  onChange: (value: string) => void;
}) {
  const choices = levelChoices(levels);
  const chosen = choices.find((level) => String(level.level) === value);
  const means = chosen && meansOf(chosen);

  return (
    <>
      <Field label="Level">
        <select
          value={value}
          disabled={disabled}
          autoFocus={autoFocus}
          onChange={(e) => onChange(e.target.value)}
          aria-label={`Level: ${of}`}
        >
          {value === NONE && <option value={NONE}>Choose a level</option>}
          {choices.map((level) => (
            <option key={level.level} value={level.level}>
              {levelLabel(level)}
            </option>
          ))}
        </select>
      </Field>
      {chosen && means && (
        <p className={`hatch-readiness-means hatch-readiness-means--${stageOf(chosen.level)?.id}`}>
          <strong>{means.head}</strong> {means.meaning} <strong>What proves it:</strong> {means.proof}
        </p>
      )}
    </>
  );
}

/**
 * A capability written here: a new one in `area`, or `capability` as it stands, open for editing in place of its own
 * lines. Level comes first, since it is what a new capability is written to prove. Statement and How to tell hold no
 * `maxLength`, so a line too long is refused in the server's words rather than silently cut.
 *
 * Editing also offers Take out of the area and Remove. Neither saves what is typed above them.
 */
export function CapabilityHereForm({
  area,
  levels,
  capability,
  onChanged,
  onClose,
}: {
  area: ReadinessArea;
  levels: readonly ReadinessLevel[];
  /** The capability being edited, or left off to add one. */
  capability?: ReadinessCapability;
  onChanged: Changed;
  onClose: () => void;
}) {
  const [level, setLevel] = useState(capability ? String(capability.level) : NONE);
  const [name, setName] = useState(capability?.name ?? '');
  const [statement, setStatement] = useState(capability?.statement ?? '');
  const [howToTell, setHowToTell] = useState(capability?.howToTell ?? '');
  const [removing, setRemoving] = useState(false);
  const { busy, error, run } = useWrite(async () => {
    await onChanged();
    onClose();
  });

  const of = capability ? capability.shortName : area.name;
  const ready = level !== NONE && draftOk(statement, howToTell);

  const save = () =>
    run(() =>
      capability
        ? writeEditHere(capability.id, area.id, Number(level), statement, howToTell, name)
        : writeAddHere(area.projectId, area.id, Number(level), statement, howToTell, name),
    );

  return (
    <>
      <FormGroup label={capability ? `Edit: ${of}` : `Add a capability: ${of}`} onCancel={onClose}>
        <LevelField levels={levels} value={level} of={of} disabled={busy} autoFocus onChange={setLevel} />
        <Field label={`Name (optional, up to ${NAME_MAX} characters)`}>
          <input
            value={name}
            disabled={busy}
            maxLength={NAME_MAX}
            onChange={(e) => setName(e.target.value)}
            aria-label={`Name, optional: ${of}`}
          />
        </Field>
        <Field label="Statement">
          <input
            value={statement}
            disabled={busy}
            onChange={(e) => setStatement(e.target.value)}
            aria-label={`Statement: ${of}`}
          />
        </Field>
        <Field label="How to tell">
          <input
            value={howToTell}
            disabled={busy}
            onChange={(e) => setHowToTell(e.target.value)}
            aria-label={`How to tell: ${of}`}
          />
        </Field>
        <div className="hatch-readiness-cap-form__presses">
          <Button
            variant="primary"
            loading={busy}
            disabled={!ready}
            aria-label={capability ? `Save: ${of}` : `Add the capability: ${of}`}
            onClick={() => void save()}
          >
            {capability ? 'Save' : 'Add the capability'}
          </Button>
          <Button disabled={busy} aria-label={`Cancel: ${of}`} onClick={onClose}>
            Cancel
          </Button>
          {capability && (
            <div className="hatch-readiness-cap-form__apart">
              <Button
                disabled={busy}
                aria-label={`Take out of the area: ${of}`}
                onClick={() => void run(() => writeTakeOut(capability.id))}
              >
                Take out of the area
              </Button>
              <Button variant="danger" disabled={busy} aria-label={`Remove: ${of}`} onClick={() => setRemoving(true)}>
                Remove
              </Button>
            </div>
          )}
        </div>
        <Refusal error={error} />
      </FormGroup>
      {/* Outside the form, so its Escape shuts the dialog alone. Drawn on the body, and only while open: see
          AreaFoot. */}
      {capability &&
        removing &&
        createPortal(
          <RemoveHereDialog capability={capability} onClose={() => setRemoving(false)} onChanged={onChanged} />,
          document.body,
        )}
    </>
  );
}

/** Brings a capability of the project that sits in no area into this one, an ambition's included. */
export function BringInForm({
  area,
  levels,
  onChanged,
  onClose,
}: {
  area: ReadinessArea;
  levels: readonly ReadinessLevel[];
  onChanged: Changed;
  onClose: () => void;
}) {
  const load = useCallback(() => getProjectCapabilities(area.projectId), [area.projectId]);
  const { data, error: unread, reload } = useLoaded<Capability[]>(load);
  const [chosenId, setChosenId] = useState(NONE);
  const [level, setLevel] = useState(NONE);
  const { busy, error, run } = useWrite(async () => {
    await onChanged();
    onClose();
  });

  const choices = data === null ? [] : unplaced(data);
  const chosen = choices.find((c) => String(c.id) === chosenId);

  const cancel = (focus: boolean) => (
    <Button disabled={busy} autoFocus={focus} aria-label={`Cancel: ${area.name}`} onClick={onClose}>
      Cancel
    </Button>
  );

  return (
    <FormGroup label={`Add an existing capability: ${area.name}`} onCancel={onClose}>
      {data === null || choices.length === 0 ? (
        <>
          {unread !== null ? (
            <>
              <p className="text-danger" role="alert">
                The capabilities could not be read: {unread}
              </p>
              <Button onClick={reload}>Try again</Button>
            </>
          ) : data === null ? (
            <p className="text-muted">Loading…</p>
          ) : (
            <p className="text-muted">Every capability of this project is already in an area.</p>
          )}
          <div className="hatch-readiness-cap-form__presses">{cancel(true)}</div>
        </>
      ) : (
        <>
          <Field label="Capability">
            <select
              value={chosen ? chosenId : NONE}
              disabled={busy}
              autoFocus
              onChange={(e) => setChosenId(e.target.value)}
              aria-label={`Capability to bring into ${area.name}`}
            >
              <option value={NONE}>Choose a capability</option>
              {choices.map((c) => (
                <option key={c.id} value={c.id}>
                  {c.shortName}
                </option>
              ))}
            </select>
          </Field>
          {chosen && <p className="hatch-readiness-cap-form__statement">{chosen.statement}</p>}
          <LevelField levels={levels} value={level} of={area.name} disabled={busy} onChange={setLevel} />
          <div className="hatch-readiness-cap-form__presses">
            <Button
              variant="primary"
              loading={busy}
              disabled={!chosen || level === NONE}
              aria-label={`Add it: ${area.name}`}
              onClick={() => void run(() => writePlace(Number(chosenId), area.id, Number(level)))}
            >
              Add it
            </Button>
            {cancel(false)}
          </div>
          <Refusal error={error} />
        </>
      )}
    </FormGroup>
  );
}

/** Moves a capability to another level of the area it is in. Move waits for a level other than its own. */
export function MoveToLevelForm({
  area,
  levels,
  capability,
  onChanged,
  onClose,
}: {
  area: ReadinessArea;
  levels: readonly ReadinessLevel[];
  capability: ReadinessCapability;
  onChanged: Changed;
  onClose: () => void;
}) {
  const [level, setLevel] = useState(String(capability.level));
  const { busy, error, run } = useWrite(async () => {
    await onChanged();
    onClose();
  });
  const of = capability.shortName;

  return (
    <FormGroup label={`Move to level: ${of}`} onCancel={onClose}>
      <LevelField levels={levels} value={level} of={of} disabled={busy} autoFocus onChange={setLevel} />
      <div className="hatch-readiness-cap-form__presses">
        <Button
          variant="primary"
          loading={busy}
          disabled={level === String(capability.level)}
          aria-label={`Move: ${of}`}
          onClick={() => void run(() => writePlace(capability.id, area.id, Number(level)))}
        >
          Move
        </Button>
        <Button disabled={busy} aria-label={`Cancel: ${of}`} onClick={onClose}>
          Cancel
        </Button>
      </div>
      <Refusal error={error} />
    </FormGroup>
  );
}

/** The speed bump in front of removing a capability: it names the epics that serve it, since removing it unlinks
    them. */
export function RemoveHereDialog({
  capability,
  onChanged,
  onClose,
}: {
  capability: ReadinessCapability;
  onChanged: Changed;
  onClose: () => void;
}) {
  const { busy, error, run } = useWrite(async () => {
    onClose();
    await onChanged();
  });

  return (
    <Modal open onClose={onClose} title={`Remove ${capability.shortName}?`}>
      <div className="hatch-readiness-cap-remove">
        <p>{removeSentence({ servedBy: capability.servedBy.map((epic) => epic.key) })}</p>
        <Refusal error={error} />
        <div className="hatch-form-actions">
          <Button disabled={busy} onClick={onClose}>
            Leave it
          </Button>
          <Button variant="danger" loading={busy} onClick={() => void run(() => writeRemoveHere(capability.id))}>
            Remove it
          </Button>
        </div>
      </div>
    </Modal>
  );
}

/** The two presses at the foot of an open area's capabilities, and whichever form one of them opened. One at a time:
    the form stands where the presses were. */
export function CapabilityFoot({
  area,
  levels,
  onChanged,
}: {
  area: ReadinessArea;
  levels: readonly ReadinessLevel[];
  onChanged: Changed;
}) {
  const [open, setOpen] = useState<'new' | 'existing' | null>(null);
  /* The press that opened the last form, which takes focus back as it is drawn again. */
  const [last, setLast] = useState<'new' | 'existing' | null>(null);

  const start = (which: 'new' | 'existing') => {
    setOpen(which);
    setLast(which);
  };
  const close = () => setOpen(null);

  if (open === 'new') return <CapabilityHereForm area={area} levels={levels} onChanged={onChanged} onClose={close} />;
  if (open === 'existing') return <BringInForm area={area} levels={levels} onChanged={onChanged} onClose={close} />;

  return (
    <div className="hatch-readiness-cap-presses">
      <Button
        className="hatch-readiness-cap-press"
        autoFocus={last === 'new'}
        aria-label={`Add a capability: ${area.name}`}
        onClick={() => start('new')}
      >
        Add a capability
      </Button>
      <Button
        className="hatch-readiness-cap-press"
        autoFocus={last === 'existing'}
        aria-label={`Add an existing capability: ${area.name}`}
        onClick={() => start('existing')}
      >
        Add an existing capability
      </Button>
    </div>
  );
}
