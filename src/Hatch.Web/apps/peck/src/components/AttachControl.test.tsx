import { renderToStaticMarkup } from 'react-dom/server';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { buttonLabelled, findAll, flush } from './testHelpers';

/* There is no DOM here to render into, so React is stood in for, as NoteScreen.test.tsx does: each `useState` keeps a
   slot in order, each `useRef` is a slot a test can put a fake element in, and each effect is kept and run by hand. */
let slots: unknown[] = [];
let refs: { current: unknown }[] = [];
let at = 0;
let refAt = 0;
let effects: (() => void | (() => void))[] = [];

vi.mock('react', async (original) => ({
  ...(await original<typeof import('react')>()),
  useState: (init: unknown) => {
    const index = at++;
    if (!(index in slots)) slots[index] = typeof init === 'function' ? (init as () => unknown)() : init;
    return [slots[index], (next: unknown) => (slots[index] = typeof next === 'function' ? (next as (was: unknown) => unknown)(slots[index]) : next)];
  },
  useRef: (init: unknown) => ((refs[refAt] ??= { current: init }), refs[refAt++]),
  useEffect: (run: () => void | (() => void)) => void effects.push(run),
}));

let signal = true;
vi.mock('../lib/useSignal', () => ({ useSignal: () => signal }));

const uploadAttachmentFile = vi.fn<(file: File) => Promise<string>>();
vi.mock('../lib/shrinkImage', () => ({ uploadAttachmentFile: (file: File) => uploadAttachmentFile(file) }));

const { AttachControl } = await import('./AttachControl');
const { TrackUpload } = await import('./trackUpload');

type Listener = (event: unknown) => void;
const handlers = new Map<string, Listener>();
const zone = {
  addEventListener: (type: string, listener: Listener) => void handlers.set(type, listener),
  removeEventListener: (type: string) => void handlers.delete(type),
};

const handle = {
  getSelection: vi.fn<() => { start: number; end: number } | null>(() => ({ start: 3, end: 3 })),
  setSelection: vi.fn<(start: number, end: number) => void>(),
  focus: vi.fn(),
  insertAtCaret: vi.fn<(text: string) => boolean>(() => true),
};
const uploading = vi.fn<(busy: boolean) => void>();

const props = (extra: { disabled?: boolean } = {}) => ({
  box: { current: handle },
  onUploading: uploading,
  actions: <button type="button">Ticket</button>,
  ...extra,
});

/** One render, with the fake zone in place and the effects run, as a mounted component would have them. */
function mount(extra: { disabled?: boolean } = {}) {
  at = 0;
  refAt = 0;
  effects = [];
  const tree = AttachControl({ ...props(extra), children: <textarea /> });
  refs[0].current = zone;
  for (const run of effects) run();
  return tree;
}

const render = () => {
  at = 0;
  refAt = 0;
  effects = [];
  return AttachControl({ ...props(), children: <textarea /> });
};
const html = () => {
  at = 0;
  refAt = 0;
  return renderToStaticMarkup(<AttachControl {...props()}><textarea /></AttachControl>);
};

const file = (name: string, type = 'application/pdf') => new File(['x'], name, { type });
const dragOf = (types: string[], files: File[] = []) => ({
  dataTransfer: { types, files, dropEffect: '' },
  preventDefault: vi.fn(),
  stopPropagation: vi.fn(),
});
const drop = (...files: File[]) => {
  const event = dragOf(['Files'], files);
  handlers.get('drop')!(event);
  return event;
};

beforeEach(() => {
  slots = [];
  refs = [];
  handlers.clear();
  signal = true;
  uploadAttachmentFile.mockReset();
  uploading.mockReset();
  handle.getSelection.mockReset().mockReturnValue({ start: 3, end: 3 });
  handle.setSelection.mockReset();
  handle.focus.mockReset();
  handle.insertAtCaret.mockReset().mockReturnValue(true);
});

describe('<AttachControl> the Attach button', () => {
  it('has an Attach button beside what the screen puts there, and a file input with no accept and no multiple', () => {
    const tree = mount();

    expect(buttonLabelled(tree, 'Attach')).toBeDefined();
    expect(buttonLabelled(tree, 'Ticket')).toBeDefined();
    const input = findAll(tree, 'input')[0];
    expect(input.props.type).toBe('file');
    expect('accept' in input.props).toBe(false);
    expect('multiple' in input.props).toBe(false);
    expect(input.props.className).toBe('peck-sr-only');
  });

  it('writes the markdown of the picked file where the caret was, and gives the caret back first', async () => {
    uploadAttachmentFile.mockResolvedValue('[invoice.pdf](/api/attachments/a1)');
    const tree = mount();
    const picked = file('invoice.pdf');

    findAll(tree, 'input')[0].props.onChange({ target: { files: [picked], value: 'C:\\invoice.pdf' } });
    await flush();

    expect(uploadAttachmentFile).toHaveBeenCalledWith(picked);
    expect(handle.setSelection).toHaveBeenCalledWith(3, 3);
    expect(handle.insertAtCaret).toHaveBeenCalledWith('[invoice.pdf](/api/attachments/a1)');
    expect(handle.setSelection.mock.invocationCallOrder[0]).toBeLessThan(handle.insertAtCaret.mock.invocationCallOrder[0]);
    expect(html()).not.toContain('role="alert"');
  });

  it('forgets the picked file, so the same file picked again is a change', () => {
    uploadAttachmentFile.mockReturnValue(new Promise(() => {}));
    const tree = mount();
    const target = { files: [file('a.pdf')], value: 'a.pdf' };

    findAll(tree, 'input')[0].props.onChange({ target });

    expect(target.value).toBe('');
  });

  it('says it is uploading, tells the screen so Save can wait, and is done when the file is in the text', async () => {
    let stored: (markdown: string) => void = () => {};
    uploadAttachmentFile.mockReturnValue(new Promise((resolve) => (stored = resolve)));
    const tree = mount();

    findAll(tree, 'input')[0].props.onChange({ target: { files: [file('a.pdf')], value: '' } });

    expect(uploading).toHaveBeenLastCalledWith(true);
    expect(html()).toContain('Uploading a file…');
    expect(html()).toMatch(/<button[^>]*disabled=""[^>]*>Attach<\/button>/);

    stored('[a.pdf](/api/attachments/a1)');
    await flush();

    expect(uploading).toHaveBeenLastCalledWith(false);
    expect(html()).not.toContain('Uploading a file');
  });

  it("shows the route's own sentence for a refusal, leaves the text alone, and lets Save go on", async () => {
    uploadAttachmentFile.mockRejectedValue(new Error('that file is too large'));
    const tree = mount();

    findAll(tree, 'input')[0].props.onChange({ target: { files: [file('a.pdf')], value: '' } });
    await flush();

    expect(handle.insertAtCaret).not.toHaveBeenCalled();
    expect(handle.setSelection).not.toHaveBeenCalled();
    expect(html()).toContain('role="alert"');
    expect(html()).toContain('that file is too large');
    expect(uploading.mock.calls.map(([busy]) => busy)).toEqual([true, false]);
  });

  it('clears an old sentence when the next file is picked', async () => {
    uploadAttachmentFile.mockRejectedValueOnce(new Error('that file is empty'));
    const tree = mount();
    findAll(tree, 'input')[0].props.onChange({ target: { files: [file('a.pdf')], value: '' } });
    await flush();
    expect(html()).toContain('that file is empty');

    uploadAttachmentFile.mockResolvedValueOnce('[b.pdf](/api/attachments/b)');
    findAll(render(), 'input')[0].props.onChange({ target: { files: [file('b.pdf')], value: '' } });
    await flush();

    expect(html()).not.toContain('that file is empty');
  });

  it('says the link could not be placed, where the box will not take it', async () => {
    uploadAttachmentFile.mockResolvedValue('[a.pdf](/api/attachments/a1)');
    handle.insertAtCaret.mockReturnValue(false);
    const tree = mount();

    findAll(tree, 'input')[0].props.onChange({ target: { files: [file('a.pdf')], value: '' } });
    await flush();

    expect(html()).toContain('its link could not be placed');
  });

  it('focuses the box where it has never had a selection', async () => {
    uploadAttachmentFile.mockResolvedValue('[a.pdf](/api/attachments/a1)');
    handle.getSelection.mockReturnValue(null);
    const tree = mount();

    findAll(tree, 'input')[0].props.onChange({ target: { files: [file('a.pdf')], value: '' } });
    await flush();

    expect(handle.setSelection).not.toHaveBeenCalled();
    expect(handle.focus).toHaveBeenCalled();
    expect(handle.insertAtCaret).toHaveBeenCalled();
  });

  it('takes no second file while one is on its way', async () => {
    uploadAttachmentFile.mockReturnValue(new Promise(() => {}));
    const tree = mount();

    findAll(tree, 'input')[0].props.onChange({ target: { files: [file('a.pdf')], value: '' } });
    findAll(tree, 'input')[0].props.onChange({ target: { files: [file('b.pdf')], value: '' } });
    await flush();

    expect(uploadAttachmentFile).toHaveBeenCalledTimes(1);
  });

  it('is disabled with no signal, and says Attach needs signal', () => {
    signal = false;

    const tree = mount();

    expect(buttonLabelled(tree, 'Attach')!.props.disabled).toBe(true);
    expect(html()).toContain('Attach needs signal.');
  });

  it('says nothing about signal where there is some, and is enabled', () => {
    const tree = mount();

    expect(buttonLabelled(tree, 'Attach')!.props.disabled).toBe(false);
    expect(html()).not.toContain('needs signal');
  });

  it('is disabled while the screen is busy', () => {
    expect(buttonLabelled(mount({ disabled: true }), 'Attach')!.props.disabled).toBe(true);
  });
});

describe('<AttachControl> a drop', () => {
  it('writes the markdown of a dropped file into the box, and claims the drop from the editor', async () => {
    uploadAttachmentFile.mockResolvedValue('![door.png](/api/images/a1)');
    mount();

    const event = drop(file('door.png', 'image/png'));
    await flush();

    expect(event.preventDefault).toHaveBeenCalled();
    expect(event.stopPropagation).toHaveBeenCalled();
    expect(handle.insertAtCaret).toHaveBeenCalledWith('![door.png](/api/images/a1)');
  });

  it('listens in the capture phase, on the four events', () => {
    const added: [string, boolean][] = [];
    zone.addEventListener = ((type: string, listener: Listener, capture?: boolean) => {
      added.push([type, capture === true]);
      handlers.set(type, listener);
    }) as typeof zone.addEventListener;

    mount();

    expect(added.sort()).toEqual([
      ['dragenter', true],
      ['dragleave', true],
      ['dragover', true],
      ['drop', true],
    ]);
    zone.addEventListener = (type, listener) => void handlers.set(type, listener);
  });

  it('uploads several files in order and joins their markdown with a newline', async () => {
    uploadAttachmentFile.mockImplementation(async (one) => `[${one.name}](/api/attachments/${one.name})`);
    mount();

    drop(file('a.pdf'), file('b.pdf'));
    await flush();

    expect(uploadAttachmentFile.mock.calls.map(([one]) => one.name)).toEqual(['a.pdf', 'b.pdf']);
    expect(handle.insertAtCaret).toHaveBeenCalledWith('[a.pdf](/api/attachments/a.pdf)\n[b.pdf](/api/attachments/b.pdf)');
  });

  it('stops at the first refusal, sends no later file, writes nothing, and names the file', async () => {
    uploadAttachmentFile.mockImplementation(async (one) => {
      if (one.name === 'b.pdf') throw new Error('that file is empty');
      return `[${one.name}](/x)`;
    });
    mount();

    drop(file('a.pdf'), file('b.pdf'), file('c.pdf'));
    await flush();
    await flush();

    expect(uploadAttachmentFile.mock.calls.map(([one]) => one.name)).toEqual(['a.pdf', 'b.pdf']);
    expect(handle.insertAtCaret).not.toHaveBeenCalled();
    expect(html()).toContain('b.pdf: that file is empty');
  });

  it('does not name the file where one was dropped', async () => {
    uploadAttachmentFile.mockRejectedValue(new Error('that file is empty'));
    mount();

    drop(file('a.pdf'));
    await flush();

    expect(html()).toContain('that file is empty');
    expect(html()).not.toContain('a.pdf:');
  });

  it('leaves a drag of text or a link alone', () => {
    mount();

    for (const type of ['dragenter', 'dragover', 'drop']) {
      const event = dragOf(['text/plain', 'text/uri-list']);
      handlers.get(type)!(event);
      expect(event.preventDefault).not.toHaveBeenCalled();
    }
    expect(uploadAttachmentFile).not.toHaveBeenCalled();
    expect(html()).not.toContain('Drop to attach');
  });

  it('says Drop to attach while a file is over the box, and stops when it leaves', () => {
    mount();

    handlers.get('dragenter')!(dragOf(['Files']));
    expect(html()).toContain('Drop to attach');

    handlers.get('dragleave')!(dragOf(['Files']));
    expect(html()).not.toContain('Drop to attach');
  });

  it('takes no drop while the screen is busy', () => {
    mount({ disabled: true });

    expect(handlers.size).toBe(0);
  });
});

describe('<AttachControl> a paste, which the editor uploads itself', () => {
  /** What `NoteBox` is handed to wrap a paste in: the control's provider's value. */
  const tracker = (tree: unknown) => (tree as { type: unknown; props: { value: <T>(work: Promise<T>) => Promise<T> } }).props.value;

  it('offers the box a way to count an upload on its way', () => {
    const tree = mount() as { type: { _context?: unknown } };

    expect(typeof tracker(tree)).toBe('function');
    expect(tree.type).toBe(TrackUpload.Provider);
  });

  it('tells the screen a pasted file is uploading until it is done, win or lose, so Save waits for it', async () => {
    const track = tracker(mount());
    let stored: (markdown: string) => void = () => {};
    const work = track(new Promise<string>((resolve) => (stored = resolve)));

    expect(uploading.mock.calls.map(([busy]) => busy)).toEqual([true]);
    stored('![a.png](/api/images/a1)');
    expect(await work).toBe('![a.png](/api/images/a1)');
    expect(uploading.mock.calls.map(([busy]) => busy)).toEqual([true, false]);

    const lost = track(Promise.reject(new Error('that file is empty')));
    await expect(lost).rejects.toThrow('that file is empty');
    expect(uploading.mock.calls.map(([busy]) => busy)).toEqual([true, false, true, false]);
  });

  it('keeps Save waiting until the last of two uploads is done', async () => {
    const track = tracker(mount());
    let first: (markdown: string) => void = () => {};
    let second: (markdown: string) => void = () => {};
    const one = track(new Promise<string>((resolve) => (first = resolve)));
    const two = track(new Promise<string>((resolve) => (second = resolve)));

    first('a');
    await one;
    expect(uploading).not.toHaveBeenCalledWith(false);

    second('b');
    await two;
    expect(uploading).toHaveBeenLastCalledWith(false);
  });

  it('counts a paste and an attached file together', async () => {
    uploadAttachmentFile.mockResolvedValue('[a.pdf](/api/attachments/a1)');
    const tree = mount();
    let pasted: (markdown: string) => void = () => {};
    const work = tracker(tree)(new Promise<string>((resolve) => (pasted = resolve)));

    findAll(tree, 'input')[0].props.onChange({ target: { files: [file('a.pdf')], value: '' } });
    await flush();
    expect(uploading).not.toHaveBeenCalledWith(false);

    pasted('x');
    await work;
    expect(uploading).toHaveBeenLastCalledWith(false);
  });
});
