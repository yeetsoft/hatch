/* The look in force, for what a component draws differently in it. Its own context rather than useTheme's, which
   throws without a provider: an egg with nobody to ask simply wears nothing. */
import { createContext, useContext } from 'react';

export const HolidayContext = createContext<string | null>(null);

export function useHolidayLook(): string | null {
  return useContext(HolidayContext);
}
