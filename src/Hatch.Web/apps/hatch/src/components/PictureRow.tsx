import { useState } from 'react';
import { PictureViewer } from './PictureViewer';
import { imageUrl } from '../lib/descriptionImage';
import type { Picture } from '../types';

/**
 * A ticket's pictures as a row of small ones, each a press that opens the
 * viewer on it.
 *
 * With none it draws nothing at all, not an empty box: a question on a ticket
 * that links no picture looks as it did before there were any.
 */
export function PictureRow({ pictures }: { pictures?: Picture[] }) {
  const [open, setOpen] = useState<number | null>(null);

  if (!pictures || pictures.length === 0) return null;

  return (
    <>
      <ul className="hatch-pictures" aria-label="Pictures">
        {pictures.map((picture, index) => (
          <li key={picture.id}>
            <button
              type="button"
              className="hatch-picture"
              aria-label={picture.name}
              title={picture.name}
              onClick={() => setOpen(index)}
            >
              <img src={imageUrl(picture.id)} alt="" loading="lazy" />
            </button>
          </li>
        ))}
      </ul>

      {/* The list can shorten under an open viewer: a text was saved, or a read came back. */}
      {open !== null && (
        <PictureViewer
          pictures={pictures}
          index={Math.min(open, pictures.length - 1)}
          onIndex={setOpen}
          onClose={() => setOpen(null)}
        />
      )}
    </>
  );
}
