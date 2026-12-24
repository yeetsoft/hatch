import { useCallback, useState } from 'react';
import { Button, Field } from '@hatch/ui';
import { getRunners, putStaiff } from '../api/client';
import { message } from '../lib/errors';
import {
  runnerChangeWords,
  runnerChoices,
  settingsChanged,
  settingsDraft,
  settingsLines,
  settingsProblem,
  settingsRequest,
} from '../lib/staiff';
import type { SettingsDraft } from '../lib/staiff';
import { useLoaded } from '../lib/useLoaded';
import type { Part } from '../types';

/**
 * The part's settings. Whoever the server lets write sees a form; anyone else
 * sees the same as text, with no control. The caller says which: the form is
 * `editable` where `adminSettingEditable` says so, which includes the local
 * person when the wall is off.
 */
export function StaiffSettings({ part, editable, reload }: { part: Part; editable: boolean; reload: () => void }) {
  if (!editable) {
    return (
      <ul className="hatch-staiff-lines">
        {settingsLines(part).map((line) => (
          <li key={line}>{line}</li>
        ))}
      </ul>
    );
  }
  return <StaiffSettingsForm part={part} reload={reload} />;
}

/**
 * The form. Its draft is `null` until somebody types, so the page's minute
 * reading never writes over what is being typed. Only here are the runners read.
 */
function StaiffSettingsForm({ part, reload }: { part: Part; reload: () => void }) {
  const load = useCallback(() => getRunners(), []);
  const { data: runners, error: runnersError } = useLoaded(load);

  const [typed, setTyped] = useState<SettingsDraft | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const draft = typed ?? settingsDraft(part);
  const problem = settingsProblem(draft);
  const set = (field: keyof SettingsDraft, value: string) => setTyped({ ...draft, [field]: value });

  async function save() {
    setBusy(true);
    setError(null);
    try {
      await putStaiff(settingsRequest(draft));
      setTyped(null);
      reload();
    } catch (err) {
      setError(message(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="hatch-staiff-settings">
      <Field label="Runner" hint={runnerChangeWords()}>
        <select value={draft.runner} onChange={(e) => set('runner', e.target.value)}>
          {runnerChoices(runners ?? [], part.runner).map((c) => (
            <option key={c.value} value={c.value}>
              {c.label}
            </option>
          ))}
        </select>
      </Field>
      <Field label="Glance model" hint="The model that glances at the board.">
        <input value={draft.glanceModel} onChange={(e) => set('glanceModel', e.target.value)} />
      </Field>
      <Field label="Look model" hint="The model that reads tickets closer.">
        <input value={draft.lookModel} onChange={(e) => set('lookModel', e.target.value)} />
      </Field>
      <Field label="Shortest gap (minutes)" hint="1 to 1440. The least time between two passes.">
        <input
          type="number"
          inputMode="numeric"
          min={1}
          max={1440}
          value={draft.gapMinutes}
          onChange={(e) => set('gapMinutes', e.target.value)}
        />
      </Field>
      <Field label="Most passes in a day" hint="1 to 1000, in any 24 hours.">
        <input
          type="number"
          inputMode="numeric"
          min={1}
          max={1000}
          value={draft.passesPerDay}
          onChange={(e) => set('passesPerDay', e.target.value)}
        />
      </Field>
      {runnersError && <p className="hatch-staiff-state text-danger">{runnersError}</p>}
      {(problem ?? error) && (
        <p className="hatch-staiff-state text-danger" role="alert">
          {problem ?? error}
        </p>
      )}
      <div className="hatch-form-actions">
        <Button
          variant="primary"
          loading={busy}
          disabled={busy || problem !== null || !settingsChanged(part, draft)}
          onClick={() => void save()}
        >
          Save
        </Button>
      </div>
    </div>
  );
}
