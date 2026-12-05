/** The first letter of a name, upper-cased. A name that is only spaces has none. */
export function initialOf(name: string): string {
  const [first] = Array.from(name.trim());
  return first === undefined ? '' : first.toUpperCase();
}
