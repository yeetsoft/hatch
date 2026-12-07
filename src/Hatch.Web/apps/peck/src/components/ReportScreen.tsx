import { useEffect, useState, type FormEvent } from 'react';
// The subpath, never the `@hatch/ui` barrel: that one brings the board's components.
import { signInHref } from '@hatch/ui/signIn';
import { keep } from '../keep';
import { daysOf, periodOf, periodOfChoice, periodSearch, periodWords, pickRefusal, pressedChoice, thisWeek, type Choice, type Period } from '../lib/reportPeriod';
import { listPath, reportPath } from '../lib/route';
import { useNow } from '../lib/useNow';
import { useReport, type ReportState } from '../lib/useReport';
import { goBack, replace, useSearch } from '../lib/useRoute';
import { useShownList } from '../lib/useShownList';
import { noticeFor } from './ListScreen';
import { PeckMark } from './PeckMark';
import { ReportBody } from './ReportBody';
import { StatusStrip } from './StatusStrip';

const CHOICES: [Choice, string][] = [
  ['this-week', 'This week'],
  ['last-week', 'Last week'],
  ['this-month', 'This month'],
  ['last-month', 'Last month'],
  ['pick', 'Pick dates'],
];

/** The two date fields and Show. A pair that makes no period is refused in a sentence, and nothing changes. */
function PickDates({ period, onPick }: { period: Period; onPick: (period: Period) => void }) {
  const [days, setDays] = useState(() => daysOf(period));
  const [refusal, setRefusal] = useState<string | null>(null);

  function show(event: FormEvent) {
    event.preventDefault();
    const why = pickRefusal(days.first, days.last);
    setRefusal(why);
    if (why === null) onPick({ kind: 'range', ...days });
  }

  return (
    <form className="peck-report-pick" noValidate onSubmit={show}>
      <label>
        First day
        <input type="date" value={days.first} onChange={(event) => setDays({ ...days, first: event.target.value })} />
      </label>
      <label>
        Last day
        <input type="date" value={days.last} onChange={(event) => setDays({ ...days, last: event.target.value })} />
      </label>
      <button type="submit" className="peck-report-show">
        Show
      </button>
      {refusal && (
        <p role="alert" className="peck-report-refusal">
          {refusal}
        </p>
      )}
    </form>
  );
}

/** The five choices as one group, and under them the date fields where dates are being picked. */
export function PeriodControl({ period, now, onChoose }: { period: Period; now: Date; onChoose: (period: Period) => void }) {
  const pressed = pressedChoice(period, now);
  const [opened, setOpened] = useState(false);
  const picking = opened || pressed === 'pick';

  return (
    <div className="peck-report-period">
      <div className="peck-report-choices" role="group" aria-label="Period">
        {CHOICES.map(([choice, label]) => (
          <button
            key={choice}
            type="button"
            className="peck-report-choice"
            aria-pressed={pressed === choice}
            aria-expanded={choice === 'pick' ? picking : undefined}
            onClick={() => {
              setOpened(choice === 'pick');
              if (choice !== 'pick') onChoose(periodOfChoice(choice, now));
            }}
          >
            {label}
          </button>
        ))}
      </div>
      {/* Keyed by the period, so the fields start from the days on screen. */}
      {picking && <PickDates key={periodSearch(period)} period={period} onPick={onChoose} />}
    </div>
  );
}

/** What stands where the report would while there is none to draw. */
export function ReportWaiting({ state, onRetry }: { state: Exclude<ReportState['kind'], 'ready' | 'missing'>; onRetry: () => void }) {
  if (state === 'loading') {
    return (
      <p className="peck-report-waiting" role="status">
        Reading the report…
      </p>
    );
  }
  if (state === 'signed-out') {
    return (
      <>
        <p className="peck-report-waiting" role="alert">
          Sign in to read the report.
        </p>
        <a className="peck-button" href={signInHref()}>
          Sign in
        </a>
      </>
    );
  }
  return (
    <>
      <p className="peck-report-waiting" role="alert">
        {state === 'no-signal' ? 'A report needs signal. It reads again when signal returns.' : 'Couldn’t read the report.'}
      </p>
      <button type="button" className="peck-button" onClick={onRetry}>
        Try again
      </button>
    </>
  );
}

/**
 * `/peck/lists/{list key}/report`: what came in and went out of a list over the
 * days the address names. Read from Hatch, so it needs signal; the list's name
 * comes from the phone's copy.
 */
export function ReportScreen({ listKey }: { listKey: string }) {
  const shown = useShownList(listKey);
  const search = useSearch();
  const now = useNow();
  const [ownerName, setOwnerName] = useState<string | undefined>(undefined);
  const named = periodOf(search);
  const period = named ?? thisWeek(now);
  const { state, retry } = useReport(listKey, period);
  const choose = (chosen: Period) => replace(reportPath(listKey) + periodSearch(chosen));

  useEffect(() => {
    let live = true;
    void keep.owner().then((owner) => {
      if (live) setOwnerName(owner?.name);
    });
    return () => {
      live = false;
    };
  }, []);

  // An address that names no days is given this week's, so a link copied from here always keeps them.
  const unnamed = named === null;
  useEffect(() => {
    if (unnamed) choose(period);
    // Once for an address that names none; `period` and `choose` are fresh every render.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [unnamed, listKey]);

  // With no signal, a list the phone does not hold cannot be told from no list at all.
  if (state.kind === 'missing' || (state.kind === 'no-signal' && shown.kind === 'none')) {
    return (
      <main className="peck-page">
        <p role="alert" className="peck-list-notice">
          {noticeFor(listKey)}
        </p>
        <a className="peck-button" href="/peck/">
          Your lists
        </a>
      </main>
    );
  }

  const listName = shown.kind === 'found' ? shown.list.full.name : listKey;

  return (
    <>
      <header className="peck-masthead peck-report-masthead">
        <div className="peck-report-masthead-inner">
          <div className="peck-report-masthead-top">
            <button type="button" className="peck-todo-back" onClick={() => goBack(listPath(listKey))}>
              ‹ Back
            </button>
            <PeckMark className="peck-mark" size={20} />
            <p className="peck-list-masthead-name">{listName} · Report</p>
          </div>
          <h1>{periodWords(period, now)}</h1>
          <PeriodControl period={period} now={now} onChoose={choose} />
        </div>
      </header>
      <StatusStrip />
      <main className="peck-page peck-report-page">
        {state.kind === 'ready' ? (
          <ReportBody
            key={periodSearch(period)}
            report={state.report}
            before={state.before}
            period={period}
            listKey={listKey}
            ownerName={ownerName}
            now={now}
          />
        ) : (
          <ReportWaiting state={state.kind} onRetry={retry} />
        )}
      </main>
    </>
  );
}
