import { describe, expect, it } from 'vitest';
import {
  canEditNote,
  noteCount,
  noteFoot,
  noteLength,
  NOTE_MAX,
  reportNotes,
  staleNoteLine,
  writableProjects,
} from './reportNote';
import type { AmbitionReport, Me, Project, ProjectNote } from '../types';

const project = (id: number, key: string, name: string) => ({ id, key, name }) as Project;
const ALPHA = project(1, 'ALP', 'Alpha');
const BETA = project(2, 'BET', 'Beta');

const NOW = new Date(2026, 10, 29, 12, 0);
const NOTE: ProjectNote = { note: 'We are close.', writtenBy: 'Ana', writtenAt: new Date(2026, 10, 25, 9, 0).toISOString() };

const report = (...rows: [string, ProjectNote | null | undefined][]) =>
  ({
    ambitions: rows.map(([projectKey, projectNote]) => ({ progress: { projectKey, projectNote } })),
  }) as unknown as AmbitionReport;

describe('reportNotes', () => {
  it('gives one note for three rows of one project', () => {
    const notes = reportNotes(report(['ALP', NOTE], ['ALP', NOTE], ['ALP', NOTE]), [ALPHA]);

    expect(notes).toEqual([{ project: ALPHA, note: NOTE }]);
  });

  it('gives each project its own, in the order of the projects', () => {
    const other = { ...NOTE, note: 'Beta is on track.' };
    const notes = reportNotes(report(['BET', other], ['ALP', NOTE]), [ALPHA, BETA]);

    expect(notes.map((n) => n.project.name)).toEqual(['Alpha', 'Beta']);
    expect(notes[1].note.note).toBe('Beta is on track.');
  });

  it('drops a note whose project the page does not name', () => {
    expect(reportNotes(report(['ZZZ', NOTE]), [ALPHA, BETA])).toEqual([]);
  });

  it('gives none where no row carries one, or the read has not arrived', () => {
    expect(reportNotes(report(['ALP', null], ['ALP', undefined]), [ALPHA])).toEqual([]);
    expect(reportNotes(null, [ALPHA])).toEqual([]);
  });

  it('keeps the note of the project that has one when the other has none', () => {
    const notes = reportNotes(report(['ALP', null], ['BET', NOTE]), [ALPHA, BETA]);

    expect(notes.map((n) => n.project.name)).toEqual(['Beta']);
  });
});

describe('writableProjects', () => {
  it('gives none until the read has arrived', () => {
    expect(writableProjects(null, [ALPHA, BETA])).toEqual([]);
  });

  it('leaves out a project with no row', () => {
    expect(writableProjects(report(['BET', null], ['BET', NOTE]), [ALPHA, BETA])).toEqual([BETA]);
    expect(writableProjects(report(), [ALPHA, BETA])).toEqual([]);
  });

  it('keeps the order of the projects, whether or not a row carries a note', () => {
    expect(writableProjects(report(['BET', NOTE], ['ALP', null]), [ALPHA, BETA])).toEqual([ALPHA, BETA]);
  });
});

describe('staleNoteLine', () => {
  const FROM = new Date(2026, 10, 16);
  const stored = (writtenAt: Date) => ({ note: 'old', writtenBy: 'Ana', writtenAt: writtenAt.toISOString() });

  it('says when a note older than the period was written, and that the report does not show it', () => {
    expect(staleNoteLine(stored(new Date(2026, 10, 3, 9)), FROM, NOW)).toBe(
      'Written on 3 November; this report does not show it.',
    );
  });

  it('says nothing of a note inside the period', () => {
    expect(staleNoteLine(stored(new Date(2026, 10, 20)), FROM, NOW)).toBeNull();
    expect(staleNoteLine(stored(FROM), FROM, NOW)).toBeNull();
  });

  it('says nothing where the period has no start, since every note shows then', () => {
    expect(staleNoteLine(stored(new Date(2020, 0, 3)), null, NOW)).toBeNull();
  });

  it('says nothing where no note is stored', () => {
    expect(staleNoteLine(null, FROM, NOW)).toBeNull();
    expect(staleNoteLine({ note: null, writtenBy: null, writtenAt: null }, FROM, NOW)).toBeNull();
  });

  it('adds the year where it is not this one', () => {
    expect(staleNoteLine(stored(new Date(2025, 11, 30)), FROM, NOW)).toBe(
      'Written on 30 December 2025; this report does not show it.',
    );
  });
});

describe('the foot and the count', () => {
  it('names who wrote the note and on which day', () => {
    expect(noteFoot(NOTE, NOW)).toBe('Written by Ana on 25 November');
  });

  it('counts after trimming, as the server does', () => {
    expect(noteLength('  hello \n')).toBe(5);
    expect(noteCount('  hello ')).toBe(`5 of ${NOTE_MAX}`);
  });
});

describe('canEditNote', () => {
  const me = (kind: Me['kind']) => ({ kind }) as Me;

  it('lets a person, and the local person, write it', () => {
    expect(canEditNote(me('person'))).toBe(true);
    expect(canEditNote(me('local'))).toBe(true);
  });

  it('does not let a key', () => {
    expect(canEditNote(me('key'))).toBe(false);
  });
});
