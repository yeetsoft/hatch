import { useEffect } from 'react';
import { keepHolidays } from '@hatch/ui/holiday';
import { getHolidays } from '../api/client';

/** The one read: asks which holidays this installation keeps and keeps the answer. A failed read changes nothing -
    the browser dresses from the last answer it kept, and the bar is not where a fetch failure is announced. */
export async function readHolidays(): Promise<void> {
  try {
    keepHolidays(await getHolidays());
  } catch {
    // Deliberately silent.
  }
}

/** Asks once per load, so the looks follow what an admin chose. Nothing is drawn for it. */
export function useHolidaysRead(): void {
  useEffect(() => {
    void readHolidays();
  }, []);
}
