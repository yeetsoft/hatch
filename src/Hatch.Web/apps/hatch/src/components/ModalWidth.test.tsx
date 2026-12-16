/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { Modal } from '@hatch/ui';

const css = readFileSync(new URL('../../../../packages/ui/src/components/Modal.css', import.meta.url), 'utf8');
const draw = (width?: 'default' | 'narrow' | 'wide') =>
  renderToStaticMarkup(
    <Modal open onClose={() => {}} title="T" width={width}>
      body
    </Modal>,
  );

describe('Modal width', () => {
  it('wears the wide class for wide, and only then', () => {
    expect(draw('wide')).toContain('hatch-modal__panel--wide');
    expect(draw()).not.toContain('hatch-modal__panel--wide');
    expect(draw('narrow')).not.toContain('hatch-modal__panel--wide');
  });

  it('caps the wide panel at 1120px, and leaves a narrower screen the panel\'s own full width', () => {
    expect(css).toMatch(/\.hatch-modal__panel--wide\s*\{\s*max-width:\s*1120px;\s*\}/);
    expect(css).toMatch(/\.hatch-modal__panel\s*\{[^}]*width:\s*100%/);
  });
});
