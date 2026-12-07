import { useLayoutEffect, useState } from 'react';

/** The px width of the element the returned ref is put on, as it changes, and
    `fallback` until it is measured, or where there is no `ResizeObserver` to
    measure with (a test's DOM): which marks and words of a chart there is room
    for depends on it. */
export function useWidth(fallback: number): [(element: HTMLElement | null) => void, number] {
  const [element, setElement] = useState<HTMLElement | null>(null);
  const [width, setWidth] = useState<number | null>(null);

  useLayoutEffect(() => {
    if (!element || typeof ResizeObserver === 'undefined') return;

    const measure = () => setWidth(element.getBoundingClientRect().width);

    measure();
    const observer = new ResizeObserver(measure);
    observer.observe(element);

    return () => observer.disconnect();
  }, [element]);

  return [setElement, width || fallback];
}
