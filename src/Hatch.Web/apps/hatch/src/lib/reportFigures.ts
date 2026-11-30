/* The words under the report's masthead, apart from the component that draws
   them: this app has no DOM test setup, so what can be wrong lives in a
   function with a test beside it.

   Nothing here adds anything up. The server worked every number out once -
   GET /api/ambitions/report - and the summary and the Slack post read the same
   ones; this file only says them. */

import { shortDay } from './ambitionReport';
import { unpricedLine } from './budget';
import { coveringWords, type Covering, type Reader } from './reportSettings';
import { moneyPhrase } from './workLog';
import type { AmbitionReport } from '../types';

/** The one sentence the sheet says where no ambition is counted. */
export const NO_AMBITION = 'No ambition is under way in this scope, and none finished in this period.';

/** What the sheet says while the read is on its way. */
export const LOADING = 'Loading…';

/** The sentence for a read that failed: the figures could not be read, and why. */
export const failedFigures = (reason: string): string => `The figures could not be read. ${reason}`;

const plural = (n: number, one: string, many: string) => `${n} ${n === 1 ? one : many}`;

/** The paragraph under the masthead, in the words of the reader the report is
    written for. The server composed both wordings with the read, so choosing
    one adds nothing and fetches nothing; null where no ambition is counted. */
export function summaryText(report: AmbitionReport, reader: Reader): string | null {
  return report.summary === null ? null : report.summary[reader];
}

/** The first cell: how many of the capabilities are delivered. */
export interface DeliveredCell {
  label: string;
  figure: string;
  /** Under the bar: "+11 in these two weeks". */
  change: string;
}

/** The second cell: what is in progress, and what else waits. */
export interface InProgressCell {
  label: string;
  figure: string;
  under: string;
}

/** The third cell: what shipped in the period. */
export interface ShippedCell {
  label: string;
  figure: string;
  under: string;
}

/** The fourth cell: the ambition likely to finish next. */
export interface NextCell {
  label: string;
  /** Its title, or "Too early to say". */
  figure: string;
  /** Its key, in Team view only, and only where there is an ambition. */
  key: string | null;
  /** "by 30 Jan", or null where there is no range to say. */
  under: string | null;
}

/** The fifth cell, Team view only: what has been spent. */
export interface SpentCell {
  label: string;
  figure: string;
  /** The lines under it: ambitions with no budget, and sessions with no price. */
  notes: string[];
}

/** Every cell of the sheet, each in the words of the reader it is written for. */
export interface ReportCells {
  delivered: DeliveredCell;
  inProgress: InProgressCell;
  shipped: ShippedCell;
  next: NextCell;
  /** Null for the client, who is shown no money. */
  spent: SpentCell | null;
}

/** The figures of a report in words, or null where no ambition is counted and
    the sheet says one sentence instead. `now` is the reader's own moment: the
    year a date is said without. */
export function reportCells(report: AmbitionReport, reader: Reader, covering: Covering, now: Date): ReportCells | null {
  if (report.ambitions.length === 0) return null;

  const { totals } = report;
  const team = reader === 'team';
  const period = coveringWords(covering);
  const counts = totals.capabilities;

  const waiting = counts.waitsOnPerson;
  const epics = `across ${plural(totals.openEpics, 'open epic', 'open epics')}`;
  const stillWaiting = `${waiting} more waiting on ${team ? 'a person' : 'a decision'}`;

  const next = totals.next;

  return {
    delivered: {
      label: team ? 'Capabilities that hold' : 'Capabilities delivered',
      figure: `${counts.holds} of ${counts.total}`,
      change: `+${totals.deliveredInPeriod} ${period}`,
    },
    inProgress: {
      label: team ? 'In flight' : 'In progress',
      figure: String(counts.inFlight),
      under: waiting > 0 ? `${epics} · ${stillWaiting}` : epics,
    },
    shipped: {
      label: `Shipped ${period}`,
      figure: plural(totals.shippedEpics, 'epic', 'epics'),
      under: plural(totals.shippedStories, 'story', 'stories'),
    },
    next: {
      label: 'Likely next to finish',
      figure: next ? next.title : 'Too early to say',
      key: team && next ? next.key : null,
      under: next ? `by ${shortDay(new Date(next.at), now)}` : null,
    },
    spent: team ? spentCell(report) : null,
  };
}

/** What has been spent: against the budgets where every ambition has one, and
    on its own, with a line saying how many have none, where one does not. */
function spentCell({ totals }: AmbitionReport): SpentCell {
  const spent = moneyPhrase(totals.spentUsd);
  const unpriced = unpricedLine(totals.unpricedSessions);

  const notes = [
    ...(totals.withoutBudget > 0
      ? [`${totals.withoutBudget} ${totals.withoutBudget === 1 ? 'ambition has' : 'ambitions have'} no budget`]
      : []),
    ...(unpriced === null ? [] : [unpriced]),
  ];

  return {
    label: 'Spent',
    figure: totals.withoutBudget > 0 ? `${spent} spent` : `${spent} of ${moneyPhrase(totals.budgetUsd)}`,
    notes,
  };
}
