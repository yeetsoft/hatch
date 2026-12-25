/* The bar over the Steer list: the selection's count, the presses that tick more, and the presses its kind allows. Each
   opens its form in place, with a line saying what Write would do. The words and the writes are lib/areaBulk's. */

import { useId, useMemo, useState } from 'react';
import { Button } from '@hatch/ui';
import {
  ACTION_WORDS,
  MIXED_WORDS,
  VERDICT_WORDS,
  actionsFor,
  emptyForm,
  isEmptyForm,
  levelLabel,
  outcomeWords,
  overCapWords,
  previewWords,
} from '../lib/areaBulk';
import type { AreaBulkResult, BulkForm, VerdictCall } from '../lib/areaBulk';
import { capFor, countWords } from '../lib/areaSelection';
import type { SelectionKind } from '../lib/areaSelection';
import { othersOf, othersWords, refusedWords } from '../lib/steerProposals';
import type { RefusedBatch } from '../lib/steerProposals';
import type { ReadinessAreaProject, ReadinessAreaRow } from '../types';

const LEVELS = [1, 2, 3, 4, 5, 6, 7, 8, 9];

export function AreaBulkToolbar({
  selected,
  rowsByKey,
  projects,
  nameOf,
  kind,
  loaded,
  total,
  done,
  reading,
  working,
  note,
  onClear,
  onSelectLoaded,
  onSelectEvery,
  onWrite,
}: {
  selected: ReadonlySet<string>;
  rowsByKey: ReadonlyMap<string, ReadinessAreaRow>;
  projects: readonly ReadinessAreaProject[];
  nameOf: (projectKey: string) => string;
  kind: SelectionKind;
  /** How many rows can be ticked among those read. */
  loaded: number;
  /** Every row the list matches. */
  total: number;
  /** Every row has been read, so the two presses to tick all of them are one. */
  done: boolean;
  /** Reading the pages for Select every match. */
  reading: boolean;
  /** A write is in flight. */
  working: boolean;
  /** A sentence under the bar: the cap, where Select every match stopped at it. */
  note: string | null;
  onClear: () => void;
  onSelectLoaded: () => void;
  onSelectEvery: () => void;
  onWrite: (form: BulkForm) => void;
}) {
  const [form, setForm] = useState<BulkForm | null>(null);
  const id = useId();
  const count = selected.size;
  const cap = capFor(kind);
  const actions = actionsFor(kind);

  /* A form open for an action the selection no longer allows closes with it. */
  const open = form !== null && actions.includes(form.action) ? form : null;

  const ticked = useMemo(
    () => [...selected].map((key) => rowsByKey.get(key)).filter((r): r is ReadinessAreaRow => r !== undefined),
    [selected, rowsByKey],
  );
  const lines = useMemo(
    () => (open ? previewWords(selected, rowsByKey, projects, open, nameOf) : []),
    [open, selected, rowsByKey, projects, nameOf],
  );

  const over = count > cap;
  const blocked = working || over || (open !== null && isEmptyForm(open));

  return (
    <section className="hatch-steer-bulk" aria-label="Change many areas at once">
      <div className="hatch-steer-bulk__bar">
        {count > 0 && (
          <>
            <span className="hatch-steer-bulk__count" role="status">
              {countWords(count)}
            </span>
            <Button className="hatch-steer-bulk__press" onClick={onClear}>
              Clear
            </Button>
          </>
        )}
        <Button className="hatch-steer-bulk__press" onClick={onSelectLoaded} disabled={loaded === 0}>
          {`Select the ${loaded.toLocaleString('en-GB')} loaded`}
        </Button>
        {!done && (
          <Button className="hatch-steer-bulk__press" onClick={onSelectEvery} disabled={reading} loading={reading}>
            {reading ? 'Reading every match…' : `Select every match (${total.toLocaleString('en-GB')})`}
          </Button>
        )}
        {count > 0 &&
          actions.map((action) => (
            <Button
              key={action}
              variant={open?.action === action ? 'primary' : 'secondary'}
              className="hatch-steer-bulk__press"
              aria-expanded={open?.action === action}
              aria-controls={`${id}-form`}
              onClick={() => setForm(open?.action === action ? null : emptyForm(action))}
            >
              {ACTION_WORDS[action]}
            </Button>
          ))}
      </div>

      {count > 0 && kind === 'mixed' && <p className="hatch-steer-bulk__note">{MIXED_WORDS}</p>}
      {note && <p className="hatch-steer-bulk__note">{note}</p>}

      {count > 0 && open && (
        <form
          id={`${id}-form`}
          className="hatch-steer-bulk__form"
          onSubmit={(e) => {
            e.preventDefault();
            if (blocked) return;
            onWrite(open);
            setForm(null);
          }}
        >
          <ActionFields form={open} ticked={ticked} onChange={setForm} />
          <div className="hatch-steer-bulk__preview" aria-live="polite">
            {lines.map((line) => (
              <p key={line}>{line}</p>
            ))}
            {over && <p className="text-danger">{overCapWords(count, cap)}</p>}
          </div>
          <div className="hatch-steer-bulk__write">
            <Button type="submit" variant="primary" className="hatch-steer-bulk__press" disabled={blocked} loading={working}>
              Write
            </Button>
            <Button className="hatch-steer-bulk__press" onClick={() => setForm(null)}>
              Cancel
            </Button>
          </div>
        </form>
      )}
    </section>
  );
}

function ActionFields({
  form,
  ticked,
  onChange,
}: {
  form: BulkForm;
  ticked: readonly ReadinessAreaRow[];
  onChange: (form: BulkForm) => void;
}) {
  const id = useId();

  if (form.action === 'goal') {
    const label = levelLabel(ticked);

    return (
      <div className="hatch-steer-bulk__fields">
        <label className="hatch-steer-bulk__field" htmlFor={`${id}-level`}>
          Goal for every ticked area
          <select
            id={`${id}-level`}
            value={form.level === null ? '' : String(form.level)}
            onChange={(e) => {
              const v = e.target.value;
              onChange({ ...form, level: v === '' ? null : v === 'clear' ? 'clear' : Number(v) });
            }}
          >
            <option value="">Choose a level…</option>
            {LEVELS.map((n) => (
              <option key={n} value={n}>{`${label} ${n}`}</option>
            ))}
            <option value="clear">Clear the goal</option>
          </select>
        </label>
        <label className="hatch-steer-bulk__field" htmlFor={`${id}-by`}>
          By
          <input
            id={`${id}-by`}
            type="date"
            value={form.by}
            disabled={typeof form.level !== 'number'}
            onChange={(e) => onChange({ ...form, by: e.target.value })}
          />
        </label>
      </div>
    );
  }

  if (form.action === 'decide') {
    return (
      <fieldset className="hatch-steer-bulk__fields hatch-steer-bulk__fieldset">
        <legend>Call on every ticked proposal</legend>
        {(Object.keys(VERDICT_WORDS) as VerdictCall[]).map((call) => (
          <label key={call} className="hatch-steer-bulk__choice">
            <input type="radio" name={`${id}-call`} checked={form.call === call} onChange={() => onChange({ ...form, call })} />
            {VERDICT_WORDS[call]}
          </label>
        ))}
      </fieldset>
    );
  }

  return (
    <p className="hatch-steer-bulk__what">
      {form.action === 'wait' ? 'Move to the front of the wait' : 'Ask for the next levels'}
    </p>
  );
}

/** A batch refused for one of its proposals: which one and why, and the press that decides the rest. The press is left
    out where no other row is still ticked. */
export function RefusedBatchOutcome({
  batch,
  selected,
  working,
  onDecideOthers,
  onDismiss,
}: {
  batch: RefusedBatch;
  selected: ReadonlySet<string>;
  /** A write is in flight. */
  working: boolean;
  onDecideOthers: () => void;
  onDismiss: () => void;
}) {
  const others = othersOf(batch, selected).length;

  return (
    <div className="hatch-steer-outcome" role="status">
      <p className="hatch-steer-outcome__line">{refusedWords(batch)}</p>
      <p className="hatch-steer-outcome__kept">The refused row stays ticked.</p>
      <div className="hatch-steer-outcome__presses">
        {others > 0 && (
          <Button variant="primary" className="hatch-steer-bulk__press" onClick={onDecideOthers} disabled={working} loading={working}>
            {othersWords(others)}
          </Button>
        )}
        <Button className="hatch-steer-bulk__press" onClick={onDismiss}>
          Dismiss
        </Button>
      </div>
    </div>
  );
}

/** What a write did: the counts, then one line for each row refused, in the server's own words, which name the row. */
export function AreaBulkOutcome({
  result,
  onDismiss,
}: {
  result: AreaBulkResult;
  onDismiss: () => void;
}) {
  return (
    <div className="hatch-steer-outcome" role="status">
      <p className="hatch-steer-outcome__line">{outcomeWords(result)}</p>
      {result.failures.length > 0 && (
        <ul className="hatch-steer-outcome__failures">
          {result.failures.map((f) => (
            <li key={f.key}>{f.sentence}</li>
          ))}
        </ul>
      )}
      {result.failures.length > 0 && result.wholeFailure === null && (
        <p className="hatch-steer-outcome__kept">The refused rows stay ticked.</p>
      )}
      <Button className="hatch-steer-bulk__press" onClick={onDismiss}>
        Dismiss
      </Button>
    </div>
  );
}
