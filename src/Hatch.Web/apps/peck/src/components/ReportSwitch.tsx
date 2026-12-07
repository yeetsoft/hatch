import type { Reader } from '../lib/reportPeriod';

/** Who the report is written for: the person reading it, or the client. Two native buttons, so the keyboard and a screen reader need nothing more. */
export function ReportSwitch({ reader, listName, onChoose }: { reader: Reader; listName: string; onChoose: (reader: Reader) => void }) {
  const choices: [Reader, string][] = [
    ['person', 'For you'],
    ['client', `For ${listName}`],
  ];
  return (
    <div className="peck-report-choices peck-report-switch" role="group" aria-label="Written for">
      {choices.map(([choice, label]) => (
        <button key={choice} type="button" className="peck-report-choice" aria-pressed={reader === choice} onClick={() => onChoose(choice)}>
          {label}
        </button>
      ))}
    </div>
  );
}
