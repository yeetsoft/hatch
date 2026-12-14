import { renderToStaticMarkup } from 'react-dom/server';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { toLocalInput } from '../lib/clockTime';
import { buttonLabelled, findAll, flush } from './testHelpers';

/* There is no DOM here to render into, so `useState` is stood in for: each call keeps a slot, in order, and `useId` is a fixed word. */
let slots: unknown[] = [];
let at = 0;
vi.mock('react', async (original) => ({
  ...(await original<typeof import('react')>()),
  useId: () => 'id',
  useRef: () => ({ current: null }),
  useState: (init: unknown) => {
    const index = at++;
    if (!(index in slots)) slots[index] = typeof init === 'function' ? (init as () => unknown)() : init;
    return [slots[index], (next: unknown) => (slots[index] = typeof next === 'function' ? (next as (was: unknown) => unknown)(slots[index]) : next)];
  },
}));

// The shared editor needs a DOM there is none of here: a plain textarea stands in, carrying what the markup
// assertions below read, and `findAll` reaches the real props off the un-rendered `<NoteBox>` element instead.
vi.mock('./NoteBox', () => ({
  NoteBox: ({ id, value, readOnly }: { id: string; value: string; readOnly?: boolean }) => (
    <textarea id={id} value={value} readOnly={readOnly} onChange={() => {}} />
  ),
  noteBoxField: () => null,
}));

const { NoteForm } = await import('./NoteForm');
const { NoteBox } = await import('./NoteBox');
const { AttachControl } = await import('./AttachControl');

const NOTE_AT = new Date(2026, 11, 5, 9, 30).getTime();
const MIN = new Date(2026, 11, 5, 9, 14, 37).getTime();
const MAX = new Date(2026, 11, 5, 11, 52, 4).getTime();
const save = vi.fn<(values: { text: string; at: Date }) => Promise<string | null>>();
const cancel = vi.fn();

const element = () => {
  at = 0;
  return NoteForm({ heading: 'Add a note', text: 'First', at: NOTE_AT, min: MIN, max: MAX, save, onCancel: cancel });
};
const html = () => {
  at = 0;
  return renderToStaticMarkup(<NoteForm heading="Add a note" text="First" at={NOTE_AT} min={MIN} max={MAX} save={save} onCancel={cancel} />);
};
const submit = async () => {
  await findAll(element(), 'form')[0].props.onSubmit({ preventDefault() {} });
  await flush();
};
const type = (text: string) => findAll(element(), NoteBox)[0].props.onChange(text);

beforeEach(() => {
  slots = [];
  save.mockReset().mockResolvedValue(null);
  cancel.mockReset();
});

describe('<NoteForm>', () => {
  it('labels both boxes, and holds the note\'s text and time', () => {
    const drawn = html();

    expect(drawn).toContain('aria-label="Add a note"');
    expect(drawn).toContain('<label for="id-text">Note</label>');
    expect(drawn).toContain('<label for="id-at">Time</label>');
    expect(drawn).toContain('>First</textarea>');
    expect(drawn).toContain(`value="${toLocalInput(new Date(NOTE_AT))}"`);
    expect(drawn).toContain('>Save<');
    expect(drawn).toContain('>Cancel<');
  });

  it('bounds the time to whole minutes inside the session', () => {
    const drawn = html();

    // 09:14:37 is read up to 09:15, 11:52:04 down to 11:52: a minute that begins or ends outside the session is not offered.
    expect(drawn).toContain(`min="${toLocalInput(new Date(2026, 11, 5, 9, 15))}"`);
    expect(drawn).toContain(`max="${toLocalInput(new Date(2026, 11, 5, 11, 52))}"`);
  });

  it('is a thumb tall in every control: the inputs and buttons carry the page\'s classes', () => {
    const drawn = html();

    expect(drawn).toContain('class="peck-session-input"');
    expect(drawn).toContain('peck-button');
  });

  it('hands save the text as typed and the moment the box names, and leaves the closing to the parent', async () => {
    type('Fixed the door');
    await submit();

    expect(save).toHaveBeenCalledWith({ text: 'Fixed the door', at: new Date(NOTE_AT) });
    expect(html()).not.toContain('role="alert"');
  });

  it('shows the sentence of a refusal, and keeps what was typed', async () => {
    save.mockResolvedValue('A note lies within its session.');
    type('Fixed the door');
    await submit();

    const drawn = html();
    expect(drawn).toContain('<p role="alert" class="peck-note-sentence">A note lies within its session.</p>');
    expect(drawn).toContain('>Fixed the door</textarea>');
  });

  it('says so where the save itself threw', async () => {
    save.mockRejectedValue(new Error('boom'));
    await submit();

    expect(html()).toContain('Hatch could not do that. Try again.');
  });

  it('will not save a blank note, and Save is shut', async () => {
    type('   ');

    expect(findAll(element(), 'button').find((button) => button.props.type === 'submit')!.props.disabled).toBe(true);
    await submit();
    expect(save).not.toHaveBeenCalled();
  });

  it('has Attach for the box, and shuts Save while a file is uploading', async () => {
    const control = findAll(element(), AttachControl)[0];
    expect(control.props.box).toBeDefined();
    expect(findAll(control, NoteBox)).toHaveLength(1);
    const saveButton = () => findAll(element(), 'button').find((button) => button.props.type === 'submit')!;
    expect(saveButton().props.disabled).toBe(false);

    control.props.onUploading(true);
    expect(saveButton().props.disabled).toBe(true);
    await submit();
    expect(save).not.toHaveBeenCalled();

    findAll(element(), AttachControl)[0].props.onUploading(false);
    expect(saveButton().props.disabled).toBe(false);
  });

  it('will not save a time that is no moment', async () => {
    findAll(element(), 'input')[0].props.onChange({ target: { value: '' } });
    await submit();

    expect(save).not.toHaveBeenCalled();
  });

  it('does nothing but cancel on Cancel', () => {
    buttonLabelled(element(), 'Cancel')!.props.onClick();

    expect(cancel).toHaveBeenCalledTimes(1);
    expect(save).not.toHaveBeenCalled();
  });

  it('wires the shared editor as a three-row box labelled Note, with no Ctrl+Enter, and leaves picture paste to NoteBox', () => {
    const box = findAll(element(), NoteBox)[0];

    expect(box.props).toMatchObject({ id: 'id-text', rows: 3, ariaLabel: 'Note', readOnly: false });
    expect(box.props.onCtrlEnter).toBeUndefined();
    expect(box.props.onPasteImage).toBeUndefined();
    expect(box.props.deferred).toBeUndefined();
  });

  it('holds the box read-only while a save is out', async () => {
    let answer: (sentence: string | null) => void = () => {};
    save.mockReturnValue(new Promise((resolve) => (answer = resolve)));
    type('Fixed the door');
    void submit();

    expect(findAll(element(), NoteBox)[0].props.readOnly).toBe(true);

    answer(null);
    await flush();
  });
});
