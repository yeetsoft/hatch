import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { UploadOutcome } from '../keep/workSession';

const uploadAttachment = vi.fn<(file: Blob, fileName: string) => Promise<UploadOutcome>>();
vi.mock('../keep', () => ({ keep: { uploadAttachment: (file: Blob, fileName: string) => uploadAttachment(file, fileName) } }));

const { uploadAttachmentFile } = await import('./shrinkImage');

const fileOf = (name: string, type: string, bytes = 5) => new File([new Uint8Array(bytes)], name, { type });

beforeEach(() => {
  uploadAttachment.mockReset();
  // A canvas is no part of Node: a picture under the cap is never drawn, so only its size is read.
  vi.stubGlobal('createImageBitmap', async () => ({ width: 10, height: 10, close() {} }));
});

describe('uploadAttachmentFile', () => {
  it('uploads a file as it is and answers a link under its name', async () => {
    uploadAttachment.mockResolvedValue({ kind: 'ok', attachment: { id: 'a1', fileName: 'invoice.pdf', contentType: 'application/pdf' } });
    const file = fileOf('invoice.pdf', 'application/pdf');

    expect(await uploadAttachmentFile(file)).toBe('[invoice.pdf](/api/attachments/a1)');
    expect(uploadAttachment).toHaveBeenCalledWith(file, 'invoice.pdf');
  });

  it('answers a picture as an image, by the type Hatch stored it as', async () => {
    uploadAttachment.mockResolvedValue({ kind: 'ok', attachment: { id: 'a2', fileName: 'door.png', contentType: 'image/png' } });

    expect(await uploadAttachmentFile(fileOf('door.png', 'image/png'))).toBe('![door.png](/api/images/a2)');
  });

  it('sends a picture under the cap unchanged', async () => {
    uploadAttachment.mockResolvedValue({ kind: 'ok', attachment: { id: 'a2', fileName: 'door.png', contentType: 'image/png' } });
    const file = fileOf('door.png', 'image/png');

    await uploadAttachmentFile(file);

    expect(uploadAttachment.mock.calls[0][0]).toBe(file);
  });

  it('draws a picture over the cap smaller before it is sent', async () => {
    const small = new Blob([new Uint8Array(1000)], { type: 'image/png' });
    const drawn: number[][] = [];
    vi.stubGlobal('createImageBitmap', async () => ({ width: 4000, height: 3000, close() {} }));
    vi.stubGlobal('document', {
      createElement: () => ({
        width: 0,
        height: 0,
        getContext: function (this: { width: number; height: number }) {
          return { drawImage: (_bitmap: unknown, _x: number, _y: number, w: number, h: number) => drawn.push([w, h]) };
        },
        toBlob: (done: (blob: Blob) => void) => done(small),
      }),
    });
    uploadAttachment.mockResolvedValue({ kind: 'ok', attachment: { id: 'a3', fileName: 'big.png', contentType: 'image/png' } });

    await uploadAttachmentFile(fileOf('big.png', 'image/png', 8 * 1024 * 1024));

    expect(drawn).toEqual([[1897, 1423]]);
    expect(uploadAttachment.mock.calls[0][0]).toBe(small);
    vi.unstubAllGlobals();
  });

  it('never shrinks what is not a picture, whatever its size', async () => {
    uploadAttachment.mockResolvedValue({ kind: 'ok', attachment: { id: 'a4', fileName: 'big.zip', contentType: 'application/zip' } });
    const createImageBitmap = vi.fn();
    vi.stubGlobal('createImageBitmap', createImageBitmap);

    await uploadAttachmentFile(fileOf('big.zip', 'application/zip', 8 * 1024 * 1024));

    expect(createImageBitmap).not.toHaveBeenCalled();
  });

  it("throws the route's own sentence for a refusal", async () => {
    uploadAttachment.mockResolvedValue({ kind: 'refused', sentence: 'that file is empty' });

    await expect(uploadAttachmentFile(fileOf('empty.txt', 'text/plain'))).rejects.toThrow('that file is empty');
  });

  it('throws Peck\'s sentence where there is no signal, and a plain one where it simply failed', async () => {
    uploadAttachment.mockResolvedValueOnce({ kind: 'needs-signal' });
    await expect(uploadAttachmentFile(fileOf('a.txt', 'text/plain'))).rejects.toThrow('Attach needs signal.');

    uploadAttachment.mockResolvedValueOnce({ kind: 'failed' });
    await expect(uploadAttachmentFile(fileOf('a.txt', 'text/plain'))).rejects.toThrow('Hatch could not do that. Try again.');
  });
});
