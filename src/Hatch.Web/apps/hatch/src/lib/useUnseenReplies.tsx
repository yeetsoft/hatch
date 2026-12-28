import { createContext, useContext, useEffect, useState } from 'react';
import type { ReactNode } from 'react';
import { useLocation } from 'react-router-dom';
import { getUnseenCount } from '../api/client';
import { ASSISTANT_SEEN } from './assistantSeen';
import { useFrameOpen } from './useFrameGateContext';
import { pollWhileVisible } from './refresh';

/** How often the count is re-read while the tab is on screen. */
export const UNSEEN_POLL_MS = 30 * 1000;

/** Zero without a provider and until a read answers, so nothing draws the mark. */
const UnseenRepliesContext = createContext(0);

/** Empty without a provider and until a read answers, so nothing draws the mark. */
const HeldRunnersContext = createContext<string[]>([]);

/**
 * Holds how many conversations have a reply their person has not seen, and which runners are held,
 * so the bar, the phone's menu button read one answer. It reads while the tab is on screen: every
 * thirty seconds, on each change of page, and as soon as the Assistant page says a reply has been seen.
 * A read that fails leaves the last answer, silently.
 */
export function UnseenRepliesProvider({ children }: { children: ReactNode }) {
  const { pathname } = useLocation();
  const [count, setCount] = useState(0);
  const [holding, setHolding] = useState<string[]>([]);
  // Held back until the page has drawn (useFrameGateContext.ts), so the page's own read goes first.
  const open = useFrameOpen();

  useEffect(() => {
    if (!open) return;
    // An answer that arrives after a newer ask, or after this effect ended, is dropped.
    let latest = 0;
    const load = () => {
      const mine = ++latest;
      getUnseenCount().then(
        (answer) => {
          if (mine === latest) {
            setCount(answer.count);
            setHolding(answer.holding ?? []);
          }
        },
        () => {},
      );
    };

    const stop = pollWhileVisible({ load, everyMs: UNSEEN_POLL_MS });
    window.addEventListener(ASSISTANT_SEEN, load);
    return () => {
      latest++;
      stop();
      window.removeEventListener(ASSISTANT_SEEN, load);
    };
  }, [pathname, open]);

  return (
    <UnseenRepliesContext.Provider value={count}>
      <HeldRunnersContext.Provider value={holding}>{children}</HeldRunnersContext.Provider>
    </UnseenRepliesContext.Provider>
  );
}

/** How many replies are waiting to be seen. */
export const useUnseenReplies = (): number => useContext(UnseenRepliesContext);

/** The names of the runners a conversation currently holds. */
export const useHeldRunners = (): string[] => useContext(HeldRunnersContext);
