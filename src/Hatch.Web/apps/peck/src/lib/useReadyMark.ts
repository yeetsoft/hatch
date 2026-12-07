import { useEffect, useState } from 'react';

/* Copied from the hatch app's `lib/useReadyMark.ts`, which Peck cannot import. */

/** Two frames on: what a layout effect measured has been drawn by then. */
const drawn = (): Promise<void> =>
  new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(() => done())));

/** An image that will not load is as drawn as it is going to be. */
const decoded = (image: HTMLImageElement): Promise<void> => image.decode().catch(() => {});

/**
 * Whether everything under the element the returned ref is put on has drawn: its
 * fonts have loaded, each image in it has decoded, and two frames have passed since.
 * A renderer prints once this is true.
 */
export function useReadyMark(): [(element: HTMLElement | null) => void, boolean] {
  const [element, setElement] = useState<HTMLElement | null>(null);
  const [ready, setReady] = useState(false);

  useEffect(() => {
    if (!element) return;

    let left = false;
    const wait = async () => {
      /* A first paint before the fonts are asked about: a face is requested only
         once something is laid out in it. */
      await drawn();
      await document.fonts.ready;
      await Promise.all([...element.querySelectorAll('img')].map(decoded));
      await drawn();
      if (!left) setReady(true);
    };
    void wait();

    return () => {
      left = true;
    };
  }, [element]);

  return [setElement, ready];
}
