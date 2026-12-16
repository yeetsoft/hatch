import { createContext, useContext, useMemo, useState } from 'react';
import type { ReactNode } from 'react';

interface PageTitleValue {
  /** The title a page has asked the tab to show, or null for the scope's own. */
  title: string | null;
  setTitle(title: string | null): void;
}

const PageTitleContext = createContext<PageTitleValue>({
  title: null,
  setTitle: () => undefined,
});

/**
 * Carries a page's own tab title up to `AppShell`, which makes the app's only
 * `document.title` write. A page sets it from an effect and clears it in that
 * effect's cleanup, so leaving the page puts the scope's title back. Mounted
 * once in `App()`, inside `ScopeProvider` and above `<AppShell />`.
 */
export function PageTitleProvider({ children }: { children: ReactNode }) {
  const [title, setTitle] = useState<string | null>(null);
  const value = useMemo(() => ({ title, setTitle }), [title]);

  return <PageTitleContext.Provider value={value}>{children}</PageTitleContext.Provider>;
}

export const usePageTitle = () => useContext(PageTitleContext);
