/* The app's width breakpoints. A media query cannot read a custom property, so
   these literals are the licensed exception to "a spacing value written here as
   a literal is a bug" - see docs/design-system-architecture.md, "The phone".
   CSS restates them verbatim in the same words; these are the values a
   component reads. */

import { useEffect, useState } from 'react';

export const PHONE_QUERY = '(max-width: 40rem)';

/**
 * Whether the viewport matches {@link PHONE_QUERY} right now.
 *
 * `window` itself is absent in this workspace's tests (plain Node, no jsdom),
 * not just `matchMedia` - the existence check has to come first or a call from
 * viewport.test.ts throws.
 */
/** Whether `query` matches right now.

    `window` itself is absent in this workspace's tests (plain Node, no jsdom),
    not just `matchMedia` - the existence check has to come first or a call from
    viewport.test.ts throws. */
function matchesMedia(query: string): boolean {
  return typeof window !== 'undefined'
    && typeof window.matchMedia === 'function'
    && window.matchMedia(query).matches;
}

/** Calls back when the match flips. Returns the unsubscribe. */
function watchMedia(query: string, onChange: (matches: boolean) => void): () => void {
  const list = window.matchMedia(query);
  const listener = (event: MediaQueryListEvent) => onChange(event.matches);
  list.addEventListener('change', listener);
  return () => list.removeEventListener('change', listener);
}

/** Whether `query` matches, re-answered as the viewport changes. */
function useMedia(query: string): boolean {
  const [matches, setMatches] = useState<boolean>(() => matchesMedia(query));

  useEffect(() => {
    const unwatch = watchMedia(query, setMatches);
    /* The viewport may have changed between the initial render and this effect. */
    setMatches(matchesMedia(query));
    return unwatch;
  }, [query]);

  return matches;
}

/** Whether the viewport matches {@link PHONE_QUERY} right now. */
export function matchesPhone(): boolean {
  return matchesMedia(PHONE_QUERY);
}

/** Whether the viewport is phone-width, re-answered as it changes. */
export function usePhone(): boolean {
  return useMedia(PHONE_QUERY);
}

/** The width up to which the bar's three menus fold into its menu button, and
    the project level marks beside the project control are not drawn. */
export const MENU_FOLD_QUERY = '(max-width: 75rem)';

/** Whether the bar folds its menus behind the menu button, re-answered as the viewport changes. */
export function useMenuFolded(): boolean {
  return useMedia(MENU_FOLD_QUERY);
}

/** The width up to which the bar draws the battery, the attention control and
    the project control in their small forms. */
export const SMALL_BAR_QUERY = '(max-width: 62.5rem)';

/** Whether the bar draws its small forms, re-answered as the viewport changes. */
export function useSmallBar(): boolean {
  return useMedia(SMALL_BAR_QUERY);
}

/** The width up to which the battery leaves the bar for a row at the top of the
    gear's panel. A fixed line for now, measured on the iPhone profile in the
    widest state (BarFitsPhoneTests, StubTheSessionReads): with the battery and
    the attention control both drawn the bar is clean from 360px up and its
    scope control runs under New issue at 359px. 361px is that line and 2px of
    slack, so both are in the bar from 362px. HA-3729 replaces it with a step
    measured from the bar itself. */
export const BATTERY_FOLD_QUERY = '(max-width: 22.5625rem)';

/** The width up to which the attention control leaves the bar for a row in the
    gear's panel, above the battery's. Measured the same way, with the battery
    already folded: the bar is clean from 312px up and the scope control runs
    under New issue at 311px. 313px is that line and 2px of slack, so the robot
    is in the bar from 314px. HA-3729 replaces it with a measured step. */
export const ROBOT_FOLD_QUERY = '(max-width: 19.5625rem)';

/** Whether the battery is folded into the gear's panel, re-answered as the viewport changes. */
export function useBatteryFolded(): boolean {
  return useMedia(BATTERY_FOLD_QUERY);
}

/** Whether the attention control is folded into the gear's panel, re-answered as the viewport changes. */
export function useRobotFolded(): boolean {
  return useMedia(ROBOT_FOLD_QUERY);
}

export const PANEL_QUERY = '(min-width: 66.25rem)';

/**
 * Whether the viewport matches {@link PANEL_QUERY} right now - wide enough to
 * dock the Assistant panel beside the page rather than send it to `/assistant`.
 *
 * `window` itself is absent in this workspace's tests (plain Node, no jsdom),
 * not just `matchMedia` - the existence check has to come first or a call from
 * viewport.test.ts throws.
 */
export function matchesWidePanel(): boolean {
  return typeof window !== 'undefined'
    && typeof window.matchMedia === 'function'
    && window.matchMedia(PANEL_QUERY).matches;
}

/** Calls back when the match flips. Returns the unsubscribe. */
function watchWidePanel(onChange: (isWide: boolean) => void): () => void {
  const query = window.matchMedia(PANEL_QUERY);
  const listener = (event: MediaQueryListEvent) => onChange(event.matches);
  query.addEventListener('change', listener);
  return () => query.removeEventListener('change', listener);
}

/** Whether the viewport is wide enough for the Assistant panel, re-answered as it changes. */
export function useWidePanel(): boolean {
  const [isWide, setIsWide] = useState<boolean>(matchesWidePanel);

  useEffect(() => {
    const unwatch = watchWidePanel(setIsWide);
    /* The viewport may have changed between the initial render and this effect. */
    setIsWide(matchesWidePanel());
    return unwatch;
  }, []);

  return isWide;
}

export const COARSE_QUERY = '(pointer: coarse)';

/**
 * Whether the viewport matches {@link COARSE_QUERY} right now - a phone or an
 * iPad alike, whatever the input happens to be, not the width breakpoint: an
 * iPad has a coarse pointer and a desk-width screen, and either query trying
 * to do both jobs would misclassify it (see docs/design-system-architecture.md,
 * "The phone").
 *
 * `window` itself is absent in this workspace's tests (plain Node, no jsdom),
 * not just `matchMedia` - the existence check has to come first or a call from
 * viewport.test.ts throws.
 */
export function matchesCoarse(): boolean {
  return typeof window !== 'undefined'
    && typeof window.matchMedia === 'function'
    && window.matchMedia(COARSE_QUERY).matches;
}

/** Calls back when the match flips. Returns the unsubscribe. */
function watchCoarse(onChange: (isCoarse: boolean) => void): () => void {
  const query = window.matchMedia(COARSE_QUERY);
  const listener = (event: MediaQueryListEvent) => onChange(event.matches);
  query.addEventListener('change', listener);
  return () => query.removeEventListener('change', listener);
}

/** Whether the pointer is coarse, re-answered as it changes. */
export function useCoarsePointer(): boolean {
  const [isCoarse, setIsCoarse] = useState<boolean>(matchesCoarse);

  useEffect(() => {
    const unwatch = watchCoarse(setIsCoarse);
    /* The pointer may have changed between the initial render and this effect. */
    setIsCoarse(matchesCoarse());
    return unwatch;
  }, []);

  return isCoarse;
}

export const STANDALONE_QUERY = '(display-mode: standalone)';

/** `navigator.standalone` is iOS Safari's own flag, non-standard and absent from lib.dom's Navigator type. */
interface NavigatorWithStandalone extends Navigator {
  standalone?: boolean;
}

/** Whether the app is running installed, given the two raw signals. Pure, so it's testable with no `window` at all. */
export function isStandalone(matchesDisplayMode: boolean, iosStandalone: boolean): boolean {
  return matchesDisplayMode || iosStandalone;
}

/**
 * Whether {@link STANDALONE_QUERY} matches right now, or iOS Safari's own flag says so.
 *
 * `window` itself is absent in this workspace's tests (plain Node, no jsdom),
 * not just `matchMedia` - the existence check has to come first or a call from
 * viewport.test.ts throws.
 */
export function matchesStandalone(): boolean {
  const matchesDisplayMode = typeof window !== 'undefined'
    && typeof window.matchMedia === 'function'
    && window.matchMedia(STANDALONE_QUERY).matches;
  const iosStandalone = typeof window !== 'undefined'
    && Boolean((window.navigator as NavigatorWithStandalone)?.standalone);

  return isStandalone(matchesDisplayMode, iosStandalone);
}

/** Calls back when the match flips. Returns the unsubscribe. */
function watchStandalone(onChange: (isStandaloneNow: boolean) => void): () => void {
  const query = window.matchMedia(STANDALONE_QUERY);
  const listener = (event: MediaQueryListEvent) => {
    const iosStandalone = Boolean((window.navigator as NavigatorWithStandalone)?.standalone);
    onChange(isStandalone(event.matches, iosStandalone));
  };
  query.addEventListener('change', listener);
  return () => query.removeEventListener('change', listener);
}

/** Whether the app is running standalone (installed), re-answered as it changes. */
export function useStandalone(): boolean {
  const [standalone, setStandalone] = useState<boolean>(matchesStandalone);

  useEffect(() => {
    const unwatch = watchStandalone(setStandalone);
    /* The display mode may have changed between the initial render and this effect. */
    setStandalone(matchesStandalone());
    return unwatch;
  }, []);

  return standalone;
}

/** How far the keyboard has pushed the visual viewport's bottom edge above
    the layout viewport's, in px. 0 wherever `visualViewport` is unsupported -
    there a `position: fixed; bottom: 0` row already sits at the true bottom,
    which is AC3's fallback. */
export function useKeyboardInset(): number {
  const [inset, setInset] = useState(0);

  useEffect(() => {
    const vv = window.visualViewport;
    if (!vv) return;
    const update = () => setInset(Math.max(0, window.innerHeight - vv.height - vv.offsetTop));
    update();
    vv.addEventListener('resize', update);
    vv.addEventListener('scroll', update);
    return () => {
      vv.removeEventListener('resize', update);
      vv.removeEventListener('scroll', update);
    };
  }, []);

  return inset;
}
