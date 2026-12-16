import { describe, expect, it } from 'vitest';
import { modalAnswersKey, panelTakesFocus } from '@hatch/ui/modalFocus';

/* No jsdom here, so the rule is driven with stubs. What it cannot reach is the
   effect in Modal.tsx around it: the opener recorded during render and given
   focus back on close. That is covered in the browser, by
   NewIssueFocusTests. */

function stubPanel(...inside: object[]) {
  return { contains: (n: unknown) => inside.includes(n as object) };
}

describe('panelTakesFocus', () => {
  it('takes focus when the panel itself is active', () => {
    const panel = stubPanel();
    expect(panelTakesFocus(panel, panel)).toBe(true);
  });

  it('takes focus when nothing is active', () => {
    expect(panelTakesFocus(stubPanel(), null)).toBe(true);
  });

  it('leaves focus on a child that took it on open', () => {
    const title = {};
    expect(panelTakesFocus(stubPanel(title), title)).toBe(false);
  });

  it('takes focus from an element outside the panel', () => {
    expect(panelTakesFocus(stubPanel({}), {})).toBe(true);
  });
});

/* The panels here are stubs: `inside` is what each contains, `row` is what `closest('[data-modal-row]')`
   answers - the same object for the panels of one row, null for a dialog on a scrim of its own. */
function stubDialog(row: object | null, ...inside: object[]) {
  return { contains: (n: unknown) => inside.includes(n as object), closest: () => row };
}

describe('modalAnswersKey', () => {
  it('answers for a lone dialog', () => {
    const lone = stubDialog(null);
    expect(modalAnswersKey([lone], null, lone)).toBe(true);
  });

  it('answers for nobody when there is no dialog or no asker', () => {
    expect(modalAnswersKey([], null, stubDialog(null))).toBe(false);
    expect(modalAnswersKey([stubDialog(null)], null, null)).toBe(false);
  });

  it('answers in a row for the dialog holding focus, and for no other', () => {
    const row = {};
    const field = {};
    const a = stubDialog(row, field);
    const b = stubDialog(row);
    const c = stubDialog(row);
    expect(modalAnswersKey([a, b, c], field, a)).toBe(true);
    expect(modalAnswersKey([a, b, c], field, b)).toBe(false);
    expect(modalAnswersKey([a, b, c], field, c)).toBe(false);
  });

  it('answers in a row for the last dialog when focus is in none of them', () => {
    const row = {};
    const a = stubDialog(row);
    const b = stubDialog(row);
    const c = stubDialog(row);
    for (const active of [null, {}, undefined]) {
      expect(modalAnswersKey([a, b, c], active, c)).toBe(true);
      expect(modalAnswersKey([a, b, c], active, a)).toBe(false);
    }
  });

  it('answers for a dialog stacked over the row, and for none in the row', () => {
    const row = {};
    const typed = {};
    const a = stubDialog(row, typed);
    const b = stubDialog(row);
    const over = stubDialog(null);
    // Focus is still in the row's first dialog, but the dialog over it is the topmost layer.
    expect(modalAnswersKey([a, b, over], typed, over)).toBe(true);
    expect(modalAnswersKey([a, b, over], typed, a)).toBe(false);
    expect(modalAnswersKey([a, b, over], typed, b)).toBe(false);
  });

  it('answers for the row again once the dialog over it is gone', () => {
    const row = {};
    const typed = {};
    const a = stubDialog(row, typed);
    const b = stubDialog(row);
    expect(modalAnswersKey([a, b], typed, a)).toBe(true);
  });

  it('answers for exactly one panel, whoever asks', () => {
    const row = {};
    const field = {};
    const panels = [stubDialog(row), stubDialog(row, field), stubDialog(row)];
    expect(panels.filter((p) => modalAnswersKey(panels, field, p))).toHaveLength(1);
    expect(panels.filter((p) => modalAnswersKey(panels, null, p))).toHaveLength(1);
  });
});
