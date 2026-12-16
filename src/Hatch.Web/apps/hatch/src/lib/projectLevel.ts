import type { Project, ProjectPriority } from '../types';

/** Which of the scope row's three glyphs was pressed. */
export type LevelGlyph = 'expedite' | 'deprioritize' | 'pause';

/** How a glyph draws: outlined at rest, filled at its own level, half-filled
    while hovered or focused and not yet there. */
export type GlyphState = 'outline' | 'filled' | 'half';

/** The glyph's own level: the one it fills at and a press toward sets. */
const OWN_LEVEL: Record<LevelGlyph, ProjectPriority> = { expedite: 'expedited', deprioritize: 'low', pause: 'paused' };

/** The level a press leaves a project at. Each glyph toggles its own level
    and sets it from any other, so pressing the up arrow on a low or paused
    project expedites it, and pausing a low one pauses it - none reads back
    to normal first. */
export function levelAfterPress(current: ProjectPriority, glyph: LevelGlyph): ProjectPriority {
  const own = OWN_LEVEL[glyph];
  return current === own ? 'normal' : own;
}

/** How a glyph should draw: filled at its own level, half while hovered or
    focused and not already there, outline otherwise. */
export function glyphState(current: ProjectPriority, glyph: LevelGlyph, active: boolean): GlyphState {
  if (current === OWN_LEVEL[glyph]) return 'filled';
  return active ? 'half' : 'outline';
}

/** The projects at each non-normal level, each in the list's own order - what
    the scope control's cluster draws beside its trigger. */
export function leveled<T extends { priority: ProjectPriority }>(projects: T[]): { expedited: T[]; low: T[]; paused: T[] } {
  return {
    expedited: projects.filter((project) => project.priority === 'expedited'),
    low: projects.filter((project) => project.priority === 'low'),
    paused: projects.filter((project) => project.priority === 'paused'),
  };
}

/**
 * Moves a project to a level: drawn at once through `onApply`, written with
 * `put`, then redrawn from the server's answer. A refused write puts the
 * original back and throws again, so the caller can say why.
 */
export async function setLevel(
  project: Project,
  level: ProjectPriority,
  { put, onApply }: { put: (request: { priority: ProjectPriority }) => Promise<Project>; onApply: (project: Project) => void },
): Promise<void> {
  onApply({ ...project, priority: level });
  try {
    onApply(await put({ priority: level }));
  } catch (err) {
    onApply(project);
    throw err;
  }
}
