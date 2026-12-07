import type { BadgeTone } from '@hatch/ui';

/** The four words a capability's or a verdict's state is told apart by - the
    one place they live, so a label never drifts from the state it names. */
export function capabilityStateLabel(state: string): string {
  switch (state) {
    case 'holds':
      return 'Holds';
    case 'does_not_hold':
      return 'Does not hold';
    case 'cannot_tell':
      return 'Cannot tell';
    case 'not_checked':
      return 'Not checked';
    default:
      return state;
  }
}

/** The tone a state's badge wears - the one place the colour is chosen, so
    Capabilities, Serves and each verdict in Passes cannot drift apart. */
export function capabilityStateTone(state: string): BadgeTone {
  switch (state) {
    case 'holds':
      return 'success';
    case 'does_not_hold':
      return 'danger';
    case 'cannot_tell':
      return 'warn';
    default:
      return 'muted';
  }
}

/** Whether an ambition's Specification carries a `## Capabilities` heading
    outside fenced code - a line, trimmed, reading that and nothing else, any
    case. A table under such a heading is stale: passes judge the rows in
    the Capabilities section, not a table in prose. The description is never
    read here; it is the person's, and a table there says nothing about what
    a pass judges. */
export function listsCapabilities(specification: string | null | undefined): boolean {
  if (!specification) return false;

  let fence: string | null = null;
  for (const line of specification.split(/\r\n|\r|\n/)) {
    const m = line.match(/^\s*(```|~~~)/);
    if (m) {
      if (fence === null) fence = m[1][0];
      else if (m[1][0] === fence) fence = null;
      continue;
    }
    if (fence === null && /^##\s+capabilities$/i.test(line.trim())) return true;
  }
  return false;
}

/** The note drawn above the Capabilities section on an ambition whose
    Specification still carries a `## Capabilities` heading - said once so a
    person reading an ambition shaped before the Specification stopped
    listing capabilities knows a pass judges the rows below, not that table.
    `shapingColumn` is the name of the column that shapes an ambition's draft
    into capabilities, or null where the ambition's project has no such row;
    with it null, the note names only the first way to clear itself. */
export function specificationTableNote(shapingColumn: string | null): string {
  const base =
    'Passes judge the capabilities listed in this section, not the table in the Specification. ' +
    'To clear it, delete the table from the Specification.';
  return shapingColumn === null ? base : `${base} Or move this ambition back to ${shapingColumn}.`;
}
