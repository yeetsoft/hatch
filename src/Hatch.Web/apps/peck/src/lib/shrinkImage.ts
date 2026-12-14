/* The DOM half of attaching a file to a note: a picture made smaller, and the
   one function every way of attaching - Attach, a drop, a paste - goes
   through. The arithmetic is in lib/attachmentImage.ts. */
import { keep } from '../keep';
import { attachmentMarkdown, encodeType, isImageType, SHRINK_ATTEMPTS, shrinkTarget } from './attachmentImage';
import { outcomeSentence } from './clockWords';

/** The file itself when it fits, else it drawn smaller onto a canvas and
    re-encoded. Gives up after SHRINK_ATTEMPTS and returns what it has: the
    server's refusal is what the person then reads. */
export async function shrink(file: File): Promise<Blob> {
  let blob: Blob = file;
  let bitmap: ImageBitmap | null = null;
  try {
    for (let attempt = 0; attempt < SHRINK_ATTEMPTS; attempt++) {
      bitmap ??= await createImageBitmap(file);
      const target = shrinkTarget(bitmap.width, bitmap.height, blob.size);
      if (!target) return blob;
      const canvas = document.createElement('canvas');
      canvas.width = target.width;
      canvas.height = target.height;
      const ctx = canvas.getContext('2d');
      if (!ctx) return blob;
      ctx.drawImage(bitmap, 0, 0, target.width, target.height);
      const next = await new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, encodeType(file.type)));
      if (!next) return blob;
      blob = next;
    }
    return blob;
  } finally {
    bitmap?.close();
  }
}

/**
 * Uploads `file` with no project named - a picture is made smaller first - and answers the markdown that links it.
 * A file Hatch refuses, or no signal, throws an `Error` whose message is the sentence to show; nothing else changes.
 */
export async function uploadAttachmentFile(file: File): Promise<string> {
  const body = isImageType(file.type) ? await shrink(file) : file;
  const outcome = await keep.uploadAttachment(body, file.name);
  if (outcome.kind === 'ok') return attachmentMarkdown({ ...outcome.attachment, fileName: outcome.attachment.fileName || file.name });
  throw new Error(outcomeSentence('attach', outcome) ?? 'Hatch could not do that. Try again.');
}
