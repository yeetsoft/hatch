import { useCallback, useRef, useState } from 'react';
import type { MouseEvent } from 'react';
import { isPlainPress, PDF_IDLE, pressReportPdf, type PdfPress } from './reportPdf';

/**
 * The state both Download PDF presses share: one press at a time, whichever of the two it was.
 * `onPress` is the links' `onClick`. A plain click is answered here and fetched; a modified or
 * middle click is the browser's, so a new tab or a save-as gets the address as it stands. While a
 * file is on its way every click is ignored.
 */
export function useReportPdf(href: string) {
  const [press, setPress] = useState<PdfPress>(PDF_IDLE);
  const busy = useRef(false);

  const onPress = useCallback(
    (event: MouseEvent<HTMLAnchorElement>) => {
      if (busy.current) {
        event.preventDefault();
        return;
      }
      if (!isPlainPress(event)) return;

      event.preventDefault();
      busy.current = true;
      void pressReportPdf(href, setPress).finally(() => {
        busy.current = false;
      });
    },
    [href],
  );

  return { ...press, onPress };
}
