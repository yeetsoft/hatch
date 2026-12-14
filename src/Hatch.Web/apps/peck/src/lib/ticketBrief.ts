/**
 * The month's tickets as a brief a person pastes or files: plain text for a message, markdown for a file. It is made
 * from what `GET /api/me/work-sessions/tickets` answered alone, so what is copied is what is on the screen. The
 * hours of the month are not in it: it names tickets and the days they were named.
 */
import type { MonthTicket } from '../keep/monthTickets';
import { dateWords, MONTHS } from './reportPeriod';

export type Brief = { month: string; tickets: readonly MonthTicket[]; hidden: number };

/** One line: whitespace and line breaks in a title fold to single spaces. */
const oneLine = (text: string): string => text.replace(/\s+/g, ' ').trim();

/** `November 2026` for `2026-11`: always with its year, so a brief filed a year on still says which. */
export function briefMonthWords(month: string): string {
  const [year, number] = month.split('-');
  return `${MONTHS[Number(number) - 1]} ${year}`;
}

/** The days a ticket was named, as `3 Nov, 5 Nov`. */
const daysWords = (ticket: MonthTicket): string => ticket.days.map((day) => dateWords(day, false)).join(', ');

/** `and 2 more outside your scope`, or `and 1 more` for one: the tickets the person may not see, none of them named. */
export const hiddenWords = (hidden: number): string => `and ${hidden} more${hidden === 1 ? '' : ' outside your scope'}`;

/** Marks a title carries in markdown, each given a backslash so the title reads as it was written. */
const escapeMarkdown = (text: string): string => text.replace(/[\\`*_[\]<>]/g, (mark) => `\\${mark}`);

/** The brief as plain text: a heading line, then a line for each ticket, and the hidden sentence where some are hidden. */
export function briefText({ month, tickets, hidden }: Brief): string {
  const lines = tickets.map((ticket) => {
    const parts = [ticket.key, oneLine(ticket.title), oneLine(ticket.column), daysWords(ticket)].filter((part) => part !== '');
    return `- ${parts.join(' · ')}`;
  });
  const blocks = [`Tickets named in ${briefMonthWords(month)}`];
  if (lines.length > 0) blocks.push(lines.join('\n'));
  if (hidden > 0) blocks.push(hiddenWords(hidden));
  return blocks.join('\n\n');
}

/** The brief as markdown: each key a link to the ticket on the board at `origin`, and the hidden sentence in italics. */
export function briefMarkdown({ month, tickets, hidden, origin }: Brief & { origin: string }): string {
  const base = origin.replace(/\/+$/, '');
  const lines = tickets.map((ticket) => {
    const rest = [escapeMarkdown(oneLine(ticket.title)), oneLine(ticket.column), daysWords(ticket)].filter((part) => part !== '');
    return `- [${ticket.key}](${base}/issues/${encodeURIComponent(ticket.key)}) ${rest.join(' · ')}`;
  });
  const blocks = [`# Tickets named in ${briefMonthWords(month)}`];
  if (lines.length > 0) blocks.push(lines.join('\n'));
  if (hidden > 0) blocks.push(`*${hiddenWords(hidden)}*`);
  return blocks.join('\n\n') + '\n';
}

/** `tickets-2026-11.md` for `2026-11`. */
export const briefFileName = (month: string): string => `tickets-${month}.md`;
