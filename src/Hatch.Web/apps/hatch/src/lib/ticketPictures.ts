/* A ticket's pictures, scanned out of its markdown - no DOM, no React.

   The images its Specification links, then those its description links: each
   once, in order of first appearance, at most MAX_PICTURES. The server says the
   same in Modules/Hatch/TicketPictures.cs; one sample and its expected list are
   pinned on both sides, so the two cannot drift. */
import type { Picture, QuestionOption } from '../types';

export const MAX_PICTURES = 12;

const PICTURE_LINK_PATTERN =
  /\[((?:\\.|[^[\]\\\n])*)\]\([ \t]*(?:https?:\/\/[^/\s()]+)?\/api\/images\/([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})(?:[?#][^\s()]*)?(?:[ \t]+"[^"\n]*")?[ \t]*\)/gi;

/** A backslash before ASCII punctuation, which markdown draws as the punctuation alone. */
const ESCAPE_PATTERN = /\\([!-/:-@[-`{-~])/g;

export function ticketPictures(specification: string | null | undefined, description: string | null | undefined): Picture[] {
  const pictures: Picture[] = [];
  const seen = new Set<string>();

  for (const text of [specification, description]) {
    for (const match of (text ?? '').matchAll(PICTURE_LINK_PATTERN)) {
      if (pictures.length === MAX_PICTURES) return pictures;

      const id = match[2].toLowerCase();
      if (seen.has(id)) continue;
      seen.add(id);

      const alt = match[1].replace(ESCAPE_PATTERN, '$1').trim();
      pictures.push({ id, name: alt || `Picture ${pictures.length + 1}` });
    }
  }

  return pictures;
}

/** The ticket's pictures that none of `options` shows, so a picture drawn on an option is not drawn again in the row. */
export function picturesOffOptions(pictures: Picture[] | undefined, options: QuestionOption[] | null): Picture[] {
  const shown = new Set(options?.map((o) => o.picture));
  return (pictures ?? []).filter((p) => !shown.has(p.id));
}

/** The place the viewer steps to for `key`, or null where the key steps nowhere: another key, or past an end. */
export function pictureStep(key: string, index: number, count: number): number | null {
  if (key !== 'ArrowLeft' && key !== 'ArrowRight') return null;
  const next = index + (key === 'ArrowLeft' ? -1 : 1);
  return next >= 0 && next < count ? next : null;
}
