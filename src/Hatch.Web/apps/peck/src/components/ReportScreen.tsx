import { useEffect, useState, type FormEvent } from 'react';
// The subpath, never the `@hatch/ui` barrel: that one brings the board's components.
import { signInHref } from '@hatch/ui/signIn';
import { keep } from '../keep';
import type { ListReport } from '../keep/report';
import { clientReport } from '../lib/clientReport';
import { clientText } from '../lib/clientText';
import { readHours, writeHours } from '../lib/hoursChoice';
import { daysOf, periodOf, periodOfChoice, periodSearch, periodWords, pickRefusal, pressedChoice, readerOf, thisWeek, type Choice, type Period, type Reader } from '../lib/reportPeriod';
import { listPath, reportPath } from '../lib/route';
import { useNow } from '../lib/useNow';
import { useReport, type ReportState } from '../lib/useReport';
import { goBack, replace, useSearch } from '../lib/useRoute';
import { useShownList } from '../lib/useShownList';
import { ClientReport } from './ClientReport';
<<<<<<< HEAD
import { DownloadPdf } from './DownloadPdf';
=======
import { CopyAsText } from './CopyAsText';
>>>>>>> refs/remotes/origin/main
import { noticeFor } from './ListScreen';
import { PeckMark } from './PeckMark';
import { ReportBody } from './ReportBody';
import { ReportSwitch } from './ReportSwitch';
import { SendPanel } from './SendPanel';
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

/** The client's version and the panel that sends it. The panel is first, so on a phone it stands above the report. */
function ClientVersion({
  listName,
  report,
  period,
  now,
  ownerName,
  listKey,
  hoursOn,
  onHours,
}: {
  listName: string;
  report: ListReport;
  period: Period;
  now: Date;
  ownerName: string | undefined;
  listKey: string;
  hoursOn: boolean;
  onHours: (on: boolean) => void;
}) {
  const answer = clientReport({ report, period, now, ownerName, hours: hoursOn });
  return (
    <div className="peck-client-layout">
      <SendPanel leftOut={report.leftOut} offered={answer.offered} seconds={report.time.countedSeconds} hoursOn={hoursOn} onHours={onHours}>
<<<<<<< HEAD
        <DownloadPdf listKey={listKey} period={period} hoursOn={hoursOn} offered={answer.offered} />
=======
        <CopyAsText text={clientText({ listName, title: periodWords(period, now), answer })} />
>>>>>>> refs/remotes/origin/main
      </SendPanel>
      <ClientReport answer={answer} listKey={listKey} />
    </div>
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
  // `answered` is whether the phone has said who the reader is: the client's version groups by it, so it waits.
  const [owner, setOwner] = useState<{ answered: boolean; name: string | undefined }>({ answered: false, name: undefined });
  const [hoursOn, setHoursOn] = useState(() => readHours(listKey));
  const named = periodOf(search);
  const period = named ?? thisWeek(now);
  const reader = readerOf(search);
  const { state, retry } = useReport(listKey, period, reader);
  const choose = (chosen: Period) => replace(reportPath(listKey) + periodSearch(chosen, reader));
  const chooseReader = (next: Reader) => replace(reportPath(listKey) + periodSearch(period, next));
  const ownerName = owner.name;

  useEffect(() => {
    let live = true;
    void keep.owner().then((found) => {
      if (live) setOwner({ answered: true, name: found?.name });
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
          <div className="peck-report-controls">
            <ReportSwitch reader={reader} listName={listName} onChoose={chooseReader} />
            <PeriodControl period={period} now={now} onChoose={choose} />
          </div>
        </div>
      </header>
      <StatusStrip />
      <main className="peck-page peck-report-page">
        {state.kind === 'ready' && reader === 'client' ? (
          owner.answered ? (
            <ClientVersion
              listName={listName}
              key={periodSearch(period, reader)}
              report={state.report}
              period={period}
              now={now}
              ownerName={ownerName}
              listKey={listKey}
              hoursOn={hoursOn}
              onHours={(on) => {
                writeHours(listKey, on);
                setHoursOn(on);
              }}
            />
          ) : (
            <ReportWaiting state="loading" onRetry={retry} />
          )
        ) : state.kind === 'ready' ? (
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
