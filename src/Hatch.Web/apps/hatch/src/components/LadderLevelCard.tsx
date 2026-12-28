import { useEffect, useRef, useState } from 'react';
import { Button, Field } from '@hatch/ui';
import {
  FILES_CHOICES,
  HOUSE_LEVEL_NAMES,
  MAX_BRIEF,
  MAX_MEANING,
  MAX_NAME,
  filesLine,
  type CapabilityDraft,
  type FilesChoice,
  type LevelDraft,
} from '../lib/ladderScreen';
import type { LadderLevel } from '../types';

export const ONLY_AN_OWNER = 'Only an owner may change the ladder.';

const FILES_WORDS: Record<FilesChoice, string> = { none: 'Nothing', epic: 'An epic', ambition: 'An ambition' };

const capabilityCount = (level: LadderLevel | undefined) => {
  const n = level?.capabilities?.length ?? 0;
  return n === 0 ? 'No standard capabilities' : `${n} ${n === 1 ? 'standard capability' : 'standard capabilities'}`;
};

interface Props {
  level: number;
  /** The level as the ladder holds it. */
  saved: LadderLevel | undefined;
  draft: LevelDraft;
  touched: boolean;
  canEdit: boolean;
  /** This card's own write is in flight. */
  saving: boolean;
  /** Any write is in flight. */
  busy: boolean;
  /** The server's refusals that name this level. */
  faults: string[];
  onChange: (draft: LevelDraft) => void;
  onSave: () => void;
  /** Open to begin with; a card holding faults is open whatever this says. */
  defaultOpen?: boolean;
}

/**
 * One level of a project's ladder. Closed it says its number, name, meaning, what raising a goal to it files
 * and how many capabilities it asks for; open, an owner edits every field and anyone else reads them as text.
 */
export function LadderLevelCard({
  level,
  saved,
  draft,
  touched,
  canEdit,
  saving,
  busy,
  faults,
  onChange,
  onSave,
  defaultOpen = false,
}: Props) {
  const [open, setOpen] = useState(defaultOpen);
  const ref = useRef<HTMLElement>(null);
  const holdsFaults = faults.length > 0;
  const isOpen = open || holdsFaults;
  // A refusal opens its card and brings it into view: it can be a long way down the page from the Save that asked.
  useEffect(() => {
    if (holdsFaults) ref.current?.scrollIntoView?.({ block: 'nearest' });
  }, [holdsFaults, faults]);

  const house = HOUSE_LEVEL_NAMES[level];
  const name = saved?.name?.trim();
  const set = (patch: Partial<LevelDraft>) => onChange({ ...draft, ...patch });
  const setCapability = (i: number, patch: Partial<CapabilityDraft>) =>
    set({ capabilities: draft.capabilities.map((c, j) => (j === i ? { ...c, ...patch } : c)) });
  const bodyId = `ladder-level-${level}-body`;

  return (
    <section ref={ref} className="hatch-ladder-level" aria-labelledby={`ladder-level-${level}-title`} data-level={level}>
      <button
        type="button"
        className="hatch-ladder-level__head"
        aria-expanded={isOpen}
        aria-controls={bodyId}
        onClick={() => setOpen(!isOpen)}
      >
        <span className="hatch-ladder-level__number">{level}</span>
        <span className="hatch-ladder-level__summary">
          <span id={`ladder-level-${level}-title`} className="hatch-ladder-level__name">
            {name ? name : <span className="text-muted">{house}</span>}
            {touched && <span className="hatch-ladder-level__unsaved"> (unsaved changes)</span>}
          </span>
          <span className="hatch-ladder-level__meaning text-muted">
            {saved?.meaning?.trim() || 'The house meaning.'}
          </span>
          <span className="hatch-ladder-level__facts text-muted">
            {filesLine(saved)}. {capabilityCount(saved)}.
          </span>
        </span>
      </button>
      {isOpen && (
        <div id={bodyId} className="hatch-ladder-level__body">
          {canEdit ? (
            <LevelForm
              draft={draft}
              house={house}
              set={set}
              setCapability={setCapability}
              saving={saving}
              busy={busy}
              touched={touched}
              onSave={onSave}
            />
          ) : (
            <LevelText saved={saved} house={house} />
          )}
        </div>
      )}
      {holdsFaults && (
        <ul className="hatch-ladder-faults text-danger" role="alert">
          {faults.map((fault, i) => (
            <li key={i}>{fault}</li>
          ))}
        </ul>
      )}
    </section>
  );
}

function LevelForm({
  draft,
  house,
  set,
  setCapability,
  saving,
  busy,
  touched,
  onSave,
}: {
  draft: LevelDraft;
  house: string;
  set: (patch: Partial<LevelDraft>) => void;
  setCapability: (i: number, patch: Partial<CapabilityDraft>) => void;
  saving: boolean;
  busy: boolean;
  touched: boolean;
  onSave: () => void;
}) {
  return (
    <div className="hatch-ladder-form">
      <Field label="Name" hint={`${draft.name.length} of ${MAX_NAME}`}>
        <input value={draft.name} placeholder={house} onChange={(e) => set({ name: e.target.value })} />
      </Field>
      <Field label="Meaning" hint={`${draft.meaning.length} of ${MAX_MEANING}`}>
        <textarea rows={3} value={draft.meaning} onChange={(e) => set({ meaning: e.target.value })} />
      </Field>
      <Field label="Raising a goal to this level files">
        <select value={draft.files} onChange={(e) => set({ files: e.target.value as FilesChoice })}>
          {FILES_CHOICES.map((choice) => (
            <option key={choice} value={choice}>
              {FILES_WORDS[choice]}
            </option>
          ))}
        </select>
      </Field>
      <div className="hatch-ladder-checks">
        <label>
          <input type="checkbox" checked={draft.design} onChange={(e) => set({ design: e.target.checked })} /> With design
        </label>
        <label>
          <input type="checkbox" checked={draft.preApproved} onChange={(e) => set({ preApproved: e.target.checked })} />{' '}
          Pre-approved
        </label>
      </div>
      <Field label="Brief" hint={`${draft.brief.length} of ${MAX_BRIEF.toLocaleString('en-US')}`}>
        <textarea rows={8} value={draft.brief} onChange={(e) => set({ brief: e.target.value })} />
      </Field>
      <h3 className="hatch-ladder-subtitle">Standard capabilities</h3>
      {draft.capabilities.length === 0 && <p className="text-muted">None.</p>}
      {draft.capabilities.map((capability, i) => (
        <fieldset className="hatch-ladder-capability" key={i}>
          <legend>Capability {i + 1}</legend>
          <Field label="Capability name">
            <input value={capability.name} onChange={(e) => setCapability(i, { name: e.target.value })} />
          </Field>
          <Field label="Statement">
            <textarea rows={2} value={capability.statement} onChange={(e) => setCapability(i, { statement: e.target.value })} />
          </Field>
          <Field label="How to tell">
            <textarea rows={2} value={capability.howToTell} onChange={(e) => setCapability(i, { howToTell: e.target.value })} />
          </Field>
          <Button onClick={() => set({ capabilities: draft.capabilities.filter((_, j) => j !== i) })}>
            Remove capability {i + 1}
          </Button>
        </fieldset>
      ))}
      <div className="hatch-form-actions">
        <Button onClick={() => set({ capabilities: [...draft.capabilities, { name: '', statement: '', howToTell: '' }] })}>
          Add a capability
        </Button>
        <Button variant="primary" loading={saving} disabled={busy || !touched} onClick={onSave}>
          Save level
        </Button>
      </div>
    </div>
  );
}

/** The same fields as text, for anyone who is not an owner. */
function LevelText({ saved, house }: { saved: LadderLevel | undefined; house: string }) {
  const capabilities = saved?.capabilities ?? [];
  return (
    <div className="hatch-ladder-form">
      <dl className="hatch-ladder-read">
        <dt>Name</dt>
        <dd>{saved?.name?.trim() || <span className="text-muted">{house} (the house name)</span>}</dd>
        <dt>Meaning</dt>
        <dd>{saved?.meaning?.trim() || <span className="text-muted">The house meaning.</span>}</dd>
        <dt>Raising a goal to this level</dt>
        <dd>{filesLine(saved)}</dd>
        <dt>Brief</dt>
        <dd className="hatch-ladder-brief">{saved?.brief?.trim() || <span className="text-muted">None.</span>}</dd>
        <dt>Standard capabilities</dt>
        <dd>
          {capabilities.length === 0 ? (
            <span className="text-muted">None.</span>
          ) : (
            <ul className="hatch-ladder-capabilities">
              {capabilities.map((c, i) => (
                <li key={i}>
                  {c.name && <strong>{c.name}: </strong>}
                  {c.statement}
                  {c.howToTell && <span className="text-muted"> How to tell: {c.howToTell}</span>}
                </li>
              ))}
            </ul>
          )}
        </dd>
      </dl>
      <p className="text-muted">{ONLY_AN_OWNER}</p>
    </div>
  );
}
