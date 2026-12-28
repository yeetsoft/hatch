import { useEffect, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { Button, Modal } from '@hatch/ui';
import { imageUrl } from '../lib/descriptionImage';
import { pictureStep } from '../lib/ticketPictures';
import { isTypingTarget } from '../lib/shortcuts';

/** One place in the viewer. A null id is a place with nothing to show, drawn as an empty frame. */
export type ViewerPicture = { id: string | null; name: string };

/**
 * One picture of a list, as large as the window allows, with Previous and Next;
 * the left and right arrow keys step too. Escape and the dialog's own Close are
 * the Modal's.
 *
 * It is portalled to the end of the body, which puts it last among the dialogs
 * in the document. Over the peek that is what makes Escape close the viewer
 * alone, and what keeps the peek's panel from clipping it.
 *
 * It holds nothing: the list and the place in it are the caller's.
 */
export function PictureViewer({
  pictures,
  index,
  onIndex,
  onClose,
  below,
}: {
  pictures: ViewerPicture[];
  index: number;
  onIndex: (index: number) => void;
  onClose: () => void;
  /** Drawn under the picture: what a caller adds for the one on screen. */
  below?: (picture: ViewerPicture, index: number) => ReactNode;
}) {
  const count = pictures.length;

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.defaultPrevented || e.altKey || e.ctrlKey || e.metaKey || e.shiftKey) return;
      if (isTypingTarget(document.activeElement as HTMLElement | null)) return;

      const next = pictureStep(e.key, index, count);
      if (next === null) return;
      e.preventDefault();
      onIndex(next);
    };

    document.addEventListener('keydown', onKeyDown);
    return () => document.removeEventListener('keydown', onKeyDown);
  }, [index, count, onIndex]);

  const picture = pictures[index];
  if (!picture) return null;

  const viewer = (
    <Modal
      open
      onClose={onClose}
      title={picture.name}
      width="wide"
      footer={
        <div className="hatch-picture-viewer-presses">
          <Button disabled={index === 0} onClick={() => onIndex(index - 1)}>
            Previous
          </Button>
          <span className="text-muted">
            {index + 1} of {count}
          </span>
          <Button disabled={index === count - 1} onClick={() => onIndex(index + 1)}>
            Next
          </Button>
        </div>
      }
    >
      <div className="hatch-picture-viewer">
        {picture.id === null ? (
          <div className="hatch-picture-viewer-image empty" aria-hidden="true" />
        ) : (
          <img className="hatch-picture-viewer-image" src={imageUrl(picture.id)} alt={picture.name} />
        )}
        {below?.(picture, index)}
      </div>
    </Modal>
  );

  // A static render has no body to portal into.
  return typeof document === 'undefined' ? viewer : createPortal(viewer, document.body);
}
