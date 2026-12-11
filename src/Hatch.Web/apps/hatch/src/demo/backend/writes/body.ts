/* Reading a request body without a cast. The body is `unknown`: each reader
   narrows it with `typeof` and `in`, and says what a missing or wrongly typed
   field is, so a handler never has to guess. */

/** The body as an object, or null where it is not one. */
export function asRecord(body: unknown): Record<string, unknown> | null {
  return typeof body === 'object' && body !== null && !Array.isArray(body) ? Object.fromEntries(Object.entries(body)) : null;
}

/** Whether the body names `field` at all, even as null. */
export function has(body: unknown, field: string): boolean {
  return typeof body === 'object' && body !== null && field in body;
}

/** A string field, or null where it is missing, null or not a string. */
export function textField(body: unknown, field: string): string | null {
  const value = asRecord(body)?.[field];
  return typeof value === 'string' ? value : null;
}

/** A whole-number field, or null where it is missing or not one. */
export function intField(body: unknown, field: string): number | null {
  const value = asRecord(body)?.[field];
  return typeof value === 'number' && Number.isInteger(value) ? value : null;
}

/** A list of whole numbers, or null where the field is not exactly that. */
export function intList(body: unknown, field: string): number[] | null {
  const value = asRecord(body)?.[field];
  if (!Array.isArray(value)) return null;
  const numbers: number[] = [];
  for (const item of value) {
    if (typeof item !== 'number' || !Number.isInteger(item)) return null;
    numbers.push(item);
  }
  return numbers;
}
