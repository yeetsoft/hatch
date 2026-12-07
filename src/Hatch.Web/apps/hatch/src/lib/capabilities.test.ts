import { describe, expect, it } from 'vitest';
import { capabilityStateLabel, capabilityStateTone, listsCapabilities, specificationTableNote } from './capabilities';

describe('capabilityStateLabel', () => {
  it('names the four words', () => {
    expect(capabilityStateLabel('holds')).toBe('Holds');
    expect(capabilityStateLabel('does_not_hold')).toBe('Does not hold');
    expect(capabilityStateLabel('cannot_tell')).toBe('Cannot tell');
    expect(capabilityStateLabel('not_checked')).toBe('Not checked');
  });

  it('gives an unknown state back unchanged', () => {
    expect(capabilityStateLabel('something_else')).toBe('something_else');
  });
});

describe('capabilityStateTone', () => {
  it('tones the four states', () => {
    expect(capabilityStateTone('holds')).toBe('success');
    expect(capabilityStateTone('does_not_hold')).toBe('danger');
    expect(capabilityStateTone('cannot_tell')).toBe('warn');
    expect(capabilityStateTone('not_checked')).toBe('muted');
  });

  it('gives an unknown state the resting tone', () => {
    expect(capabilityStateTone('something_else')).toBe('muted');
  });
});

describe('listsCapabilities', () => {
  it('finds the heading', () => {
    expect(listsCapabilities('## Capabilities\n\n| a | b |\n')).toBe(true);
  });

  it('finds it in any case', () => {
    expect(listsCapabilities('## capabilities')).toBe(true);
    expect(listsCapabilities('## CAPABILITIES')).toBe(true);
  });

  it('finds it with surrounding spaces', () => {
    expect(listsCapabilities('  ##   Capabilities  ')).toBe(true);
  });

  it('does not match a trailing word', () => {
    expect(listsCapabilities('## Capabilities table')).toBe(false);
  });

  it('does not match a deeper heading', () => {
    expect(listsCapabilities('### Capabilities')).toBe(false);
  });

  it('skips a heading inside a backtick fence', () => {
    expect(listsCapabilities('```\n## Capabilities\n```\n')).toBe(false);
  });

  it('skips a heading inside a tilde fence', () => {
    expect(listsCapabilities('~~~\n## Capabilities\n~~~\n')).toBe(false);
  });

  it('finds a heading after a closed fence', () => {
    expect(listsCapabilities('```\nnot it\n```\n## Capabilities\n')).toBe(true);
  });

  it('gives false for null, undefined and empty', () => {
    expect(listsCapabilities(null)).toBe(false);
    expect(listsCapabilities(undefined)).toBe(false);
    expect(listsCapabilities('')).toBe(false);
  });

  it('gives false for a description-style table with no heading', () => {
    expect(listsCapabilities('| a | b |\n| - | - |\n')).toBe(false);
  });
});

describe('specificationTableNote', () => {
  it('names the column given', () => {
    expect(specificationTableNote('Shape')).toBe(
      'Passes judge the capabilities listed in this section, not the table in the Specification. ' +
        'To clear it, delete the table from the Specification. Or move this ambition back to Shape.',
    );
  });

  it('names only the first way with no column', () => {
    expect(specificationTableNote(null)).toBe(
      'Passes judge the capabilities listed in this section, not the table in the Specification. ' +
        'To clear it, delete the table from the Specification.',
    );
  });
});
