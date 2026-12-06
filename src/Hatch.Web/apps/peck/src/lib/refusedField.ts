/**
 * Which field of the form a refusal of Hatch's belongs beside. A key taken is a
 * `409`; a `400` names the key in its own words where it is the key that is
 * wrong, and is the name's otherwise.
 */
export function refusedField(status: number, sentence: string): 'key' | 'name' {
  if (status === 409) return 'key';
  return /\bkey\b|^ALL\b/i.test(sentence) ? 'key' : 'name';
}
