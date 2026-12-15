import { describe, expect, it } from 'vitest';
import { modalViewport } from '@hatch/ui/modalViewport';

/* The pure read only. That the overlay follows it on a real phone cannot be
   seen in the driver, which raises no keyboard. */

describe('modalViewport', () => {
  it('fills the space above the keyboard', () => {
    expect(modalViewport({ innerHeight: 844, height: 500, offsetTop: 0 })).toEqual({ top: 0, bottom: 344, height: 500 });
  });

  it('follows the visual viewport when the phone has panned', () => {
    expect(modalViewport({ innerHeight: 844, height: 500, offsetTop: 120 })).toEqual({ top: 120, bottom: 224, height: 500 });
  });

  it('is null with no keyboard', () => {
    expect(modalViewport({ innerHeight: 844, height: 844, offsetTop: 0 })).toBeNull();
  });

  it('is null for a collapsed toolbar', () => {
    expect(modalViewport({ innerHeight: 844, height: 790, offsetTop: 0 })).toBeNull();
  });

  it('is null for a pinch-zoom', () => {
    expect(modalViewport({ innerHeight: 844, height: 500, offsetTop: 0, scale: 2 })).toBeNull();
  });
});
