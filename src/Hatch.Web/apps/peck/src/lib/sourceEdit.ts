import type { SourceValue } from '../keep/changes';
import type { TodoFull } from '../keep/types';

/** What a link that is not a web address is told. */
export const BAD_LINK = 'A link has to start with http:// or https://.';

/** The kinds a source has, in the order the control lists them. */
export const SOURCE_KINDS = ['meeting', 'slack', 'email', 'other'] as const;
export type SourceKind = (typeof SOURCE_KINDS)[number];

export const isWebLink = (link: string): boolean => /^https?:\/\//i.test(link);

/** The part of a source one control changes; `null` for the whole of it means none. */
export type SourcePatch = { kind?: string; quote?: string; link?: string; name?: string } | null;

export type SourceOutcome = { kind: 'keep' } | { kind: 'refused'; sentence: string } | { kind: 'save'; source: SourceValue };

/** The kind a source is drawn as: one Hatch does not know reads as `other`, as the label does. Null for no source. */
export function kindOf(source: TodoFull['source']): SourceKind | null {
  if (source === null) return null;
  return (SOURCE_KINDS as readonly string[]).includes(source.kind) ? (source.kind as SourceKind) : 'other';
}

const trimmed = (text: string | null | undefined): string => text?.trim() ?? '';

/**
 * What changing one part of a source comes to. Hatch takes a source whole and
 * needs it to have a kind, so what is sent is `{ kind, quote, link, name }`
 * with the parts the person did not touch as they stand. A quote, a link or a
 * name typed with no kind goes as `other`; `null` clears all four as `{}`. A
 * link that is not a web address is refused, so nothing is queued that Hatch
 * would only set aside; so is a change that leaves the source as it was.
 */
export function sourceOutcome(current: TodoFull['source'], patch: SourcePatch): SourceOutcome {
  if (patch === null) return current === null ? { kind: 'keep' } : { kind: 'save', source: {} };

  const had = {
    kind: trimmed(current?.kind),
    quote: trimmed(current?.quote),
    link: trimmed(current?.link),
    name: trimmed(current?.name),
  };
  const next = {
    kind: patch.kind !== undefined ? trimmed(patch.kind) : had.kind,
    quote: patch.quote !== undefined ? trimmed(patch.quote) : had.quote,
    link: patch.link !== undefined ? trimmed(patch.link) : had.link,
    name: patch.name !== undefined ? trimmed(patch.name) : had.name,
  };

  if (next.link !== '' && !isWebLink(next.link)) return { kind: 'refused', sentence: BAD_LINK };
  if (next.kind === '' && (next.quote !== '' || next.link !== '' || next.name !== '')) next.kind = 'other';
  if (next.kind === had.kind && next.quote === had.quote && next.link === had.link && next.name === had.name) return { kind: 'keep' };
  if (next.kind === '') return { kind: 'save', source: {} };
  return { kind: 'save', source: next };
}
