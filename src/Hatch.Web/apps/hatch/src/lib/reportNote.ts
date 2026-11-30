/* The pure side of the team's note in the report: which notes the rows carry,
   the sentences around them, and who may edit. Nothing here touches React or
   the network; components/ReportNote.tsx and ReportNoteDialog.tsx hold the
   state. The note itself is plain text, and no function here makes it
   anything else. */

import { longDay } from './ambitionReport';
import type { AmbitionReport, Me, Project, ProjectNote, ProjectReportNote } from '../types';

/** The most a note may hold, measured after trimming. The server's own bound. */
export const NOTE_MAX = 1000;

/** A project and the note it has in the report's period. */
export interface ReportNoteEntry<P extends { key: string } = Project> {
  project: P;
  note: ProjectNote;
}

/**
 * The notes the report's rows carry, one for each project, in the order of
 * `projects`. A project has one note, so every row of it carries the same one
 * and it is drawn once. A row whose project is not in `projects` is dropped
 * (the note belongs to a project the page does not name); a note written
 * outside the period is on no row, so it is not here.
 */
export function reportNotes<P extends { key: string }>(
  report: AmbitionReport | null,
  projects: P[],
): ReportNoteEntry<P>[] {
  if (report === null) return [];

  const byKey = new Map<string, ProjectNote>();
  for (const { progress } of report.ambitions) {
    if (progress.projectNote && !byKey.has(progress.projectKey)) byKey.set(progress.projectKey, progress.projectNote);
  }

  const entries: ReportNoteEntry<P>[] = [];
  for (const project of projects) {
    const note = byKey.get(project.key);
    if (note) entries.push({ project, note });
  }

  return entries;
}

/**
 * The projects the report has a row for, in the order of `projects`: the ones
 * whose note it will draw once saved. A note rides on its project's rows, so one
 * written for a project with no row is drawn nowhere. Empty until the read lands.
 */
export function writableProjects(report: AmbitionReport | null, projects: Project[]): Project[] {
  if (report === null) return [];

  const counted = new Set(report.ambitions.map(({ progress }) => progress.projectKey));

  return projects.filter((project) => counted.has(project.key));
}

/** "Written by Ana on 3 November": the foot of a note, in Team view only. */
export function noteFoot(note: ProjectNote, now: Date): string {
  return `Written by ${note.writtenBy} on ${longDay(new Date(note.writtenAt), now)}`;
}

/** The line the dialog shows over a stored note this report does not show:
    "Written on 3 November; this report does not show it." Null where the note
    is within the period, where there is none, and where the period has no one
    start ("since each ambition started" shows every note). */
export function staleNoteLine(stored: ProjectReportNote | null, from: Date | null, now: Date): string | null {
  if (stored === null || stored.note === null || stored.writtenAt === null || from === null) return null;

  const written = new Date(stored.writtenAt);
  if (written.getTime() >= from.getTime()) return null;

  return `Written on ${longDay(written, now)}; this report does not show it.`;
}

/** How many characters the server will count in `text`: it trims first. */
export const noteLength = (text: string): number => text.trim().length;

/** The count under the box: "12 of 1000". */
export const noteCount = (text: string): string => `${noteLength(text)} of ${NOTE_MAX}`;

/** Whether the caller may write a note. A key may read it and may not write
    it, the same as New ambition. */
export const canEditNote = (me: Me | null): boolean => me?.kind !== 'key';
