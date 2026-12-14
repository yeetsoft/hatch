import { describe, expect, it } from 'vitest';
import {
  IMAGE_MAX_BYTES,
  attachmentMarkdown,
  attachmentUrl,
  dragHasFiles,
  encodeType,
  imageUrl,
  isImageType,
  shrinkTarget,
} from './attachmentImage';

describe('isImageType', () => {
  it('is the four pictures Hatch stores, and nothing else', () => {
    for (const type of ['image/png', 'image/jpeg', 'image/gif', 'image/webp']) expect(isImageType(type)).toBe(true);
    for (const type of ['image/svg+xml', 'image/heic', 'application/pdf', 'text/plain', '']) expect(isImageType(type)).toBe(false);
  });
});

describe('shrinkTarget', () => {
  it('is null at the cap and under it', () => {
    expect(shrinkTarget(4000, 3000, IMAGE_MAX_BYTES)).toBeNull();
    expect(shrinkTarget(4000, 3000, 1)).toBeNull();
  });

  it('scales both sides by sqrt(0.9 * cap / size), floored', () => {
    expect(shrinkTarget(4000, 3000, 8 * 1024 * 1024)).toEqual({ width: 1897, height: 1423 });
  });

  it('never returns a side of zero', () => {
    expect(shrinkTarget(1, 1, 1e12)).toEqual({ width: 1, height: 1 });
    expect(shrinkTarget(2, 1000, 1e12)).toEqual({ width: 1, height: 1 });
  });
});

describe('encodeType', () => {
  it('keeps JPEG and WebP, and writes everything else as PNG', () => {
    expect(encodeType('image/jpeg')).toBe('image/jpeg');
    expect(encodeType('image/webp')).toBe('image/webp');
    expect(encodeType('image/png')).toBe('image/png');
    expect(encodeType('image/gif')).toBe('image/png');
  });
});

describe('dragHasFiles', () => {
  it('is true only for a drag that carries files', () => {
    expect(dragHasFiles(['text/plain', 'Files'])).toBe(true);
    expect(dragHasFiles(['text/plain', 'text/uri-list'])).toBe(false);
    expect(dragHasFiles([])).toBe(false);
    expect(dragHasFiles(null)).toBe(false);
    expect(dragHasFiles(undefined)).toBe(false);
  });
});

describe('attachmentMarkdown', () => {
  it('draws a picture as an image over the images route', () => {
    expect(attachmentMarkdown({ id: 'abc', fileName: 'door.png', contentType: 'image/png' })).toBe('![door.png](/api/images/abc)');
    expect(imageUrl('abc')).toBe('/api/images/abc');
  });

  it('links anything else, under its name, over the attachments route', () => {
    expect(attachmentMarkdown({ id: 'abc', fileName: 'invoice.pdf', contentType: 'application/pdf' })).toBe('[invoice.pdf](/api/attachments/abc)');
    expect(attachmentUrl('abc')).toBe('/api/attachments/abc');
  });

  it('escapes the brackets and backslashes of a name, so the link stays one link', () => {
    expect(attachmentMarkdown({ id: 'x', fileName: 'a [1] b\\c.txt', contentType: 'text/plain' })).toBe('[a \\[1\\] b\\\\c.txt](/api/attachments/x)');
  });

  it('names a nameless file by what it is', () => {
    expect(attachmentMarkdown({ id: 'x', fileName: '', contentType: 'image/gif' })).toBe('![image](/api/images/x)');
    expect(attachmentMarkdown({ id: 'x', fileName: '', contentType: 'application/zip' })).toBe('[attachment](/api/attachments/x)');
  });
});
