import { isValidElement, type ReactNode } from 'react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { buttonLabelled, findAll, type Found } from './testHelpers';

/* There is no DOM here to render into, so React is stood in for: each `useState` keeps a slot in order, and each effect is kept and run by hand. */
let slots: unknown[] = [];
let at = 0;
let effects: (() => void | (() => void))[] = [];
vi.mock('react', async (original) => ({
  ...(await original<typeof import('react')>()),
  useState: (init: unknown) => {
    const index = at++;
    if (!(index in slots)) slots[index] = typeof init === 'function' ? (init as () => unknown)() : init;
    return [slots[index], (next: unknown) => (slots[index] = typeof next === 'function' ? (next as (was: unknown) => unknown)(slots[index]) : next)];
  },
  useEffect: (run: () => void | (() => void)) => void effects.push(run),
}));
// The sheet is drawn into the body, outside the form around the button: here it stands where it is asked for.
vi.mock('react-dom', () => ({ createPortal: (node: ReactNode) => node }));

const { TicketButton } = await import('./TicketButton');
const { wontFitWords } = await import('../lib/ticketKeys');
const { TicketSheet } = await import('./WaitOnItSheet');

/** A box as far as the button reads it: its text, its selection and its limit, and what it was told. */
function aBox(value: string, start: number, end: number, maxLength = -1) {
  return { value, selectionStart: start, selectionEnd: end, maxLength, focus: vi.fn(), setSelectionRange: vi.fn() };
}

const onInsert = vi.fn<(text: string, caret: number) => void>();
let field: ReturnType<typeof aBox>;
const draw = () => {
  at = 0;
  effects = [];
  return TicketButton({ box: () => field as unknown as HTMLTextAreaElement, onInsert });
};
const sheetIn = (node: ReactNode): Found | undefined => {
  if (Array.isArray(node)) return node.map(sheetIn).find((one) => one !== undefined);
  if (!isValidElement(node)) return undefined;
  const found = node as Found;
  return found.type === TicketSheet ? found : sheetIn(found.props.children as ReactNode);
};
const press = () => buttonLabelled(draw(), 'Ticket')!.props.onClick();
const settle = () => effects.forEach((run) => run());
const status = () => findAll(draw(), 'span').find((span) => span.props.role === 'status');

beforeEach(() => {
  slots = [];
  onInsert.mockReset();
  vi.stubGlobal('document', { body: {} });
  field = aBox('Fixed the door', 14, 14);
});

describe('<TicketButton>', () => {
  it('is a Ticket button that submits nothing, with no sheet until it is pressed', () => {
    const button = buttonLabelled(draw(), 'Ticket')!;

    expect(button.props.type).toBe('button');
    expect(sheetIn(draw())).toBeUndefined();
  });

  it('opens the sheet that names a ticket when pressed', () => {
    press();

    expect(sheetIn(draw())).toBeDefined();
  });

  it('has no status line until there is something to say, so a form keeps its own one', () => {
    expect(status()).toBeUndefined();
  });

  it('is shut where the box is', () => {
    at = 0;
    const button = TicketButton({ box: () => null, onInsert, disabled: true });

    expect(findAll(button, 'button')[0].props.disabled).toBe(true);
  });

  it('writes the key picked at the caret, with a space, and puts the caret after it', () => {
    press();

    sheetIn(draw())!.props.onPick({ key: 'HA-12', title: 'Fix the door', column: 'To Do' });

    expect(onInsert).toHaveBeenCalledWith('Fixed the door HA-12', 20);
    expect(sheetIn(draw())).toBeUndefined();
  });

  it('writes where the caret stood as the button was pressed, and over what was selected', () => {
    field = aBox('Fixed the door', 6, 9);
    press();
    // The box moved on while the sheet was open: the selection that counts is the one at the press.
    field.selectionStart = 0;
    field.selectionEnd = 0;

    sheetIn(draw())!.props.onPick({ key: 'HA-12', title: '', column: '' });

    expect(onInsert).toHaveBeenCalledWith('Fixed HA-12 door', 11);
  });

  it('gives the box its focus and caret back once the screen has taken the text', () => {
    press();
    sheetIn(draw())!.props.onPick({ key: 'HA-12', title: '', column: '' });

    draw();
    settle();

    expect(field.focus).toHaveBeenCalled();
    expect(field.setSelectionRange).toHaveBeenCalledWith(20, 20);
  });

  it('closes the sheet and writes nothing where it is closed', () => {
    press();
    sheetIn(draw())!.props.onClose();

    expect(sheetIn(draw())).toBeUndefined();
    expect(onInsert).not.toHaveBeenCalled();
  });

  describe('in a box with a limit', () => {
    it('writes a key that fits', () => {
      field = aBox('123456', 6, 6, 12);
      press();

      sheetIn(draw())!.props.onPick({ key: 'HA-12', title: '', column: '' });

      expect(onInsert).toHaveBeenCalledWith('123456 HA-12', 12);
    });

    it('writes nothing where the key will not fit, and says so beside the button', () => {
      field = aBox('1234567', 7, 7, 12);
      press();

      sheetIn(draw())!.props.onPick({ key: 'HA-12', title: '', column: '' });

      expect(onInsert).not.toHaveBeenCalled();
      expect(status()?.props.children).toBe(wontFitWords(12));
      expect(wontFitWords(300)).toBe('That key will not fit in 300 characters.');
    });

    it('takes the line away when the button is pressed again', () => {
      field = aBox('1234567', 7, 7, 12);
      press();
      sheetIn(draw())!.props.onPick({ key: 'HA-12', title: '', column: '' });

      press();

      expect(status()).toBeUndefined();
    });
  });
});

describe('<TicketSheet>', () => {
  it('is the search to name a ticket, with landed tickets offered', () => {
    const sheet = TicketSheet({ onPick: vi.fn(), onClose: vi.fn() });

    expect(sheet.props).toMatchObject({ use: 'name', title: 'Name a ticket', waitsOn: [] });
  });
});
