/* The board's markdown box: the editor in @hatch/ui, wired to this app.

   The component itself (packages/ui/src/components/MarkdownEditor.tsx) knows
   nothing of Hatch. What is Hatch's is here, once, so no caller repeats it: the
   theme it is coloured for, where a pasted image is stored (shrunk, uploaded
   against `attachmentProjectId`, and turned into markdown), which pastes count
   as an image (only what Hatch stores - an SVG is left alone, not uploaded and
   refused), and where a failure to load is logged. */

import { useCallback } from 'react';
import { useTheme } from '@hatch/ui';
import { useHolidayLook } from '@hatch/ui/holiday';
import { MarkdownEditor as Editor, type MarkdownEditorHandle, type MarkdownEditorProps } from '@hatch/ui/markdownEditor';
import { uploadAttachment } from '../api/client';
import { clientLogger } from '../lib/clientLogger';
import { imageMarkdown, pastedImage } from '../lib/descriptionImage';
import { shrink } from '../lib/shrinkImage';

export type { MarkdownEditorHandle };

const acceptsImage = (file: File) => pastedImage([file]) !== null;

const logLoadError = (message: string) => clientLogger.error('The editor failed to load', { message });

type Props = Omit<MarkdownEditorProps, 'resolved' | 'themeVersion' | 'onPasteImage' | 'acceptsImage' | 'onLoadError'> & {
  /** The project a pasted image's upload is sent against, so the attachment
      it creates can be linked. */
  attachmentProjectId?: number | null;
};

export function MarkdownEditor({ attachmentProjectId, ...props }: Props) {
  const { resolved, palette } = useTheme();
  const look = useHolidayLook();
  const onPasteImage = useCallback(
    async (file: File) => {
      const blob = await shrink(file);
      const { id } = await uploadAttachment(blob, file.name || 'image.png', attachmentProjectId);
      return imageMarkdown(id);
    },
    [attachmentProjectId],
  );
  return (
    <Editor
      {...props}
      resolved={resolved}
      themeVersion={`${palette}|${look}`}
      onPasteImage={onPasteImage}
      acceptsImage={acceptsImage}
      onLoadError={logLoadError}
    />
  );
}
