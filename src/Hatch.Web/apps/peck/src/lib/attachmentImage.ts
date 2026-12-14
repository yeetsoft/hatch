/* Pure functions for a file attached to a note - no DOM, no canvas. This app's
   vitest runs in plain Node, so the half that touches createImageBitmap and a
   canvas lives in lib/shrinkImage.ts. Ported from apps/hatch/src/lib/
   descriptionImage.ts: apps never import each other's code. */

/** The picture types Hatch stores and every browser draws: the four the board's
    logo upload takes, so a picture here is one the board would also preview. */
export const IMAGE_TYPES: readonly string[] = ['image/png', 'image/jpeg', 'image/gif', 'image/webp'];

/** The largest body the server stores. Mirrors PersonPhoto.MaxBytes
    (src/Hatch.Api/Common/PersonPhoto.cs), the only place it is enforced - this
    copy decides only when to shrink before sending. */
export const IMAGE_MAX_BYTES = 2 * 1024 * 1024;

/** How many times a picture is re-encoded smaller before it is sent as it is
    and the server's refusal is what the person reads. */
export const SHRINK_ATTEMPTS = 4;

export const imageUrl = (id: string) => `/api/images/${id}`;

export const attachmentUrl = (id: string) => `/api/attachments/${id}`;

/** Whether a file is a picture Hatch stores and the note can draw. */
export const isImageType = (type: string): boolean => IMAGE_TYPES.includes(type);

/** The size to draw a too-large image at, or null when it already fits. Both
    sides scale by the square root of the byte ratio - bytes follow area - aimed
    at 90% of the cap so the re-encode lands under it rather than on it. */
export function shrinkTarget(
  width: number,
  height: number,
  bytes: number,
  maxBytes = IMAGE_MAX_BYTES,
): { width: number; height: number } | null {
  if (bytes <= maxBytes) return null;
  const scale = Math.sqrt((0.9 * maxBytes) / bytes);
  return { width: Math.max(1, Math.floor(width * scale)), height: Math.max(1, Math.floor(height * scale)) };
}

/** What a canvas re-encodes a source type as. `toBlob` cannot write GIF, so
    GIF - and PNG, which is lossless - come out as PNG. */
export function encodeType(sourceType: string): 'image/jpeg' | 'image/webp' | 'image/png' {
  if (sourceType === 'image/jpeg') return 'image/jpeg';
  if (sourceType === 'image/webp') return 'image/webp';
  return 'image/png';
}

/** Whether a drag carries at least one file, as opposed to dragged text or a
    link - both of which also populate `DataTransfer.types` but never with
    `'Files'`. */
export function dragHasFiles(types: readonly string[] | null | undefined): boolean {
  return (types ?? []).includes('Files');
}

/** The markdown for an uploaded attachment - image syntax for a type the note
    draws, link syntax for everything else. */
export function attachmentMarkdown(a: { id: string; fileName: string; contentType: string }): string {
  const picture = isImageType(a.contentType);
  const escaped = a.fileName.replace(/\\/g, '\\\\').replace(/\[/g, '\\[').replace(/\]/g, '\\]');
  const name = escaped === '' ? (picture ? 'image' : 'attachment') : escaped;
  return picture ? `![${name}](${imageUrl(a.id)})` : `[${name}](${attachmentUrl(a.id)})`;
}
