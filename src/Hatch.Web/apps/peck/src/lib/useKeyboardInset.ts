import { useEffect } from 'react';

const PROPERTY = '--peck-keyboard';

/**
 * How tall the on-screen keyboard stands, as `--peck-keyboard` on the root:
 * the comment bar sits above it, `bottom: var(--peck-keyboard, 0px)`. Read
 * from `visualViewport`, which shrinks as the keyboard rises; a browser with
 * none leaves the variable unset, and the bar sits at the foot of the screen.
 */
export function useKeyboardInset(): void {
  useEffect(() => {
    const viewport = window.visualViewport;
    if (!viewport) return;

    const update = () => {
      const inset = Math.max(0, window.innerHeight - viewport.height - viewport.offsetTop);
      document.documentElement.style.setProperty(PROPERTY, `${inset}px`);
    };

    update();
    viewport.addEventListener('resize', update);
    viewport.addEventListener('scroll', update);
    return () => {
      viewport.removeEventListener('resize', update);
      viewport.removeEventListener('scroll', update);
      document.documentElement.style.removeProperty(PROPERTY);
    };
  }, []);
}
