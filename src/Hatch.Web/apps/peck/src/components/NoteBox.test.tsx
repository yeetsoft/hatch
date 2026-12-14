import { beforeEach, describe, expect, it, vi } from 'vitest';
import { uploadAttachmentFile } from '../lib/shrinkImage';

// The shared editor needs a DOM there is none of here, and so does the theme: `NoteBox` is called as a function and
// the element it answers is read, so what it hands the editor is what is asserted. `useContext` is what a control
// round the box would provide.
let track: (<T>(work: Promise<T>) => Promise<T>) | null = null;
vi.mock('react', async (original) => ({ ...(await original<typeof import('react')>()), useContext: () => track }));
vi.mock('@hatch/ui/markdownEditor', () => ({ MarkdownEditor: () => null }));
vi.mock('../lib/useResolvedTheme', () => ({ useResolvedTheme: () => 'light' }));
vi.mock('../lib/shrinkImage', () => ({ uploadAttachmentFile: vi.fn() }));

const { NoteBox } = await import('./NoteBox');

const drawn = () => NoteBox({ id: 'n', value: '', onChange: () => {}, rows: 3, ariaLabel: 'Note' });
const pasted = new File(['x'], 'a.png', { type: 'image/png' });

beforeEach(() => {
  track = null;
  vi.mocked(uploadAttachmentFile).mockReset().mockResolvedValue('![a.png](/api/images/a1)');
});

describe('<NoteBox>', () => {
  it('hands a pasted picture to the one function every way of attaching goes through', async () => {
    const paste = drawn().props.onPasteImage as (file: File) => Promise<string>;

    expect(await paste(pasted)).toBe('![a.png](/api/images/a1)');
    expect(uploadAttachmentFile).toHaveBeenCalledWith(pasted);
  });

  it('has a control round it count the upload, so Save waits for a pasted picture', async () => {
    const counted: Promise<unknown>[] = [];
    track = (work) => {
      counted.push(work);
      return work;
    };

    await (drawn().props.onPasteImage as (file: File) => Promise<string>)(pasted);

    expect(counted).toHaveLength(1);
  });

  it('takes the four pictures Hatch stores, and leaves any other paste alone', () => {
    const accepts = drawn().props.acceptsImage as (file: File) => boolean;

    for (const type of ['image/png', 'image/jpeg', 'image/gif', 'image/webp']) expect(accepts(new File(['x'], 'a', { type }))).toBe(true);
    for (const type of ['image/svg+xml', 'text/plain', 'application/pdf']) expect(accepts(new File(['x'], 'a', { type }))).toBe(false);
  });
});
