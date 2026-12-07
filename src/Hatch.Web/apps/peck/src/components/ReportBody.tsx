import { useState, type MouseEvent, type ReactNode } from 'react';
import type { ListReport } from '../keep/report';
import { ageWords } from '../lib/ageWords';
import { isPlainClick } from '../lib/plainClick';
import { inAndOutRows, type Bucket, type Unit } from '../lib/reportChart';
import type { Period } from '../lib/reportPeriod';
import { readView, writeView, type ReportView } from '../lib/reportView';
import { agedAt, askerRows, askerWords, engineeringFigures, nothingIn, sourceRows, tilesOf, type BarRow } from '../lib/reportWords';
import { todoPath } from '../lib/route';
import { timeWords } from '../lib/timeWords';
import { go } from '../lib/useRoute';
import { ReportChart } from './ReportChart';
import { OUTSIDE_SCOPE, ticketHref } from './TicketChips';

/** How many todos "Time by todo" shows before it is asked for the rest. */
export const TIMES_SHOWN = 10;

function Card({ title, className, children }: { title: string; className: string; children: ReactNode }) {
  return (
    <section className={`peck-report-card ${className}`}>
      <h2 className="peck-report-heading">{title}</h2>
      {children}
    </section>
  );
}

/** Names with a bar each. The words say everything the bar does, so the bar is not read out. Keyed by place: a name typed as "You" shares the reader’s label. */
function Bars({ rows }: { rows: BarRow[] }) {
  return (
    <ul className="peck-report-bars">
      {rows.map((row, index) => (
        <li key={index} className="peck-report-bar-row">
          <span className="peck-report-bar-label">{row.label}</span>
          <span className="peck-report-bar" aria-hidden="true">
            <span className="peck-report-bar-fill" style={{ width: `${Math.round(row.share * 100)}%` }} />
          </span>
          <span className="peck-report-bar-words">{row.words}</span>
        </li>
      ))}
    </ul>
  );
}

/** The card's switch: the chart or the table, the same numbers either way. A group of two buttons, the pressed one filled and underlined. */
function ViewSwitch({ view, onChoose }: { view: ReportView; onChoose: (view: ReportView) => void }) {
  return (
    <div className="peck-report-choices peck-report-view" role="group" aria-label="View">
      {(['chart', 'table'] as const).map((choice) => (
        <button key={choice} type="button" className="peck-report-choice" aria-pressed={view === choice} onClick={() => onChoose(choice)}>
          {choice === 'chart' ? 'Chart' : 'Table'}
        </button>
      ))}
    </div>
  );
}

function Days({ report, rows, unit }: { report: ListReport; rows: Bucket[]; unit: Unit }) {
  return (
    <table className="peck-report-table">
      <thead>
        <tr>
          <th scope="col">{unit === 'day' ? 'Day' : 'Week'}</th>
          <th scope="col">Came in</th>
          <th scope="col">Done</th>
          <th scope="col">Dropped</th>
        </tr>
      </thead>
      <tbody>
        {rows.map((row) => (
          <tr key={row.first}>
            <th scope="row">{row.words}</th>
            <td>{row.cameIn}</td>
            <td>{row.done}</td>
            <td>{row.dropped}</td>
          </tr>
        ))}
      </tbody>
      <tfoot>
        <tr>
          <th scope="row">Total</th>
          <td>{report.totals.cameIn}</td>
          <td>{report.totals.done}</td>
          <td>{report.totals.dropped}</td>
        </tr>
      </tfoot>
    </table>
  );
}

function Engineering({ report }: { report: ListReport }) {
  const named = report.shipped.filter((ticket) => ticket.key !== '');
  const hidden = report.shipped.length - named.length;
  return (
    <>
      <ul className="peck-report-figures">
        {engineeringFigures(report).map((figure) => (
          <li key={figure.words}>
            <span className="peck-report-figure">{figure.value}</span> <span className="peck-report-figure-words">{figure.words}</span>
          </li>
        ))}
      </ul>
      {named.length > 0 && (
        <ul className="peck-report-rows" aria-label="Shipped">
          {named.map((ticket) => (
            <li key={ticket.key}>
              <a className="peck-report-row" href={ticketHref(ticket.key)} target="_blank" rel="noopener noreferrer">
                <span className="peck-count">{ticket.key}</span>
                <span className="peck-report-row-title">{ticket.title}</span>
              </a>
            </li>
          ))}
        </ul>
      )}
      {hidden > 0 && <p className="peck-report-note">{`${hidden} shipped ${OUTSIDE_SCOPE}.`}</p>}
    </>
  );
}

function OldestOpen({ report, listKey, ownerName }: { report: ListReport; listKey: string; ownerName?: string }) {
  if (report.oldestOpen.length === 0) return <p className="peck-report-note">Nothing was left open.</p>;
  const at = agedAt(report);
  return (
    <ul className="peck-report-rows">
      {report.oldestOpen.map((todo) => {
        const href = todoPath(listKey, todo.key);
        const asker = askerWords(todo.askedBy?.name, ownerName);
        const asked = todo.timesAsked > 1 ? `asked ${todo.timesAsked}×` : '';
        return (
          <li key={todo.key}>
            <a
              className="peck-report-row"
              href={href}
              // The scroll is not remembered: that would mark a report opened straight from a link as one Back can leave.
              onClick={(event: MouseEvent<HTMLAnchorElement>) => {
                if (!isPlainClick(event)) return;
                event.preventDefault();
                go(href);
              }}
            >
              <span className="peck-report-row-title">{todo.title}</span>
              <span className="peck-report-row-meta">{[asker, ageWords(todo.madeAt, at), asked].filter(Boolean).join(' · ')}</span>
            </a>
          </li>
        );
      })}
    </ul>
  );
}

function TimeByTodo({ report, ownerName }: { report: ListReport; ownerName?: string }) {
  const [all, setAll] = useState(false);
  const { todos } = report.time;
  if (todos.length === 0) return <p className="peck-report-note">No time was kept in this period.</p>;
  const rest = todos.length - TIMES_SHOWN;
  return (
    <>
      <ul className="peck-report-rows">
        {(all ? todos : todos.slice(0, TIMES_SHOWN)).map((todo) => (
          <li key={todo.key} className="peck-report-row">
            <span className="peck-report-row-title">{todo.title}</span>
            <span className="peck-report-row-meta">
              {[askerWords(todo.askedBy?.name, ownerName), timeWords(todo.countedSeconds)].filter(Boolean).join(' · ')}
            </span>
          </li>
        ))}
      </ul>
      {rest > 0 && (
        <button type="button" className="peck-report-more" aria-expanded={all} onClick={() => setAll(!all)}>
          {all ? 'Show fewer' : `Show ${rest} more`}
        </button>
      )}
    </>
  );
}

export interface ReportBodyProps {
  report: ListReport;
  /** The week or month before's report, for how came in compares; null for picked dates, or where it was not read. */
  before: ReportBodyProps['report'] | null;
  period: Period;
  listKey: string;
  ownerName?: string;
  now: Date;
}

/** Everything a report says, from what it is given alone: the tiles, then the cards. */
export function ReportBody({ report, before, period, listKey, ownerName, now }: ReportBodyProps) {
  const askers = askerRows(report, ownerName);
  const { unit, rows } = inAndOutRows(report.days, period, now);
  const [view, setView] = useState<ReportView>(readView);
  return (
    <>
      {nothingIn(report) && <p className="peck-report-empty">Nothing happened in this period.</p>}
      <ul className="peck-report-tiles">
        {tilesOf({ report, before, period, now, ownerName }).map((tile) => (
          <li key={tile.title} className="peck-report-card peck-report-tile">
            <h2 className="peck-report-tile-title">{tile.title}</h2>
            <p className="peck-report-tile-value">{tile.value}</p>
            {tile.line && <p className="peck-report-note">{tile.line}</p>}
          </li>
        ))}
      </ul>
      <div className="peck-report-grid">
        <Card title={`In and out, by ${unit}`} className="peck-report-days">
          <ViewSwitch
            view={view}
            onChoose={(next) => {
              setView(next);
              writeView(next);
            }}
          />
          {view === 'chart' ? <ReportChart days={report.days} period={period} now={now} /> : <Days report={report} rows={rows} unit={unit} />}
        </Card>
        <div className="peck-report-side">
          <Card title="Who asked" className="peck-report-askers">
            {askers.length > 0 ? <Bars rows={askers} /> : <p className="peck-report-note">Nothing came in or went out.</p>}
          </Card>
          <Card title="Where it came from" className="peck-report-sources">
            <Bars rows={sourceRows(report)} />
          </Card>
        </div>
        <Card title="With engineering" className="peck-report-engineering">
          <Engineering report={report} />
        </Card>
        <Card title="Oldest still open" className="peck-report-oldest">
          <OldestOpen report={report} listKey={listKey} ownerName={ownerName} />
        </Card>
        <Card title="Time by todo" className="peck-report-times">
          <TimeByTodo report={report} ownerName={ownerName} />
        </Card>
      </div>
    </>
  );
}
