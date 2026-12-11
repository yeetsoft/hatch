/// <reference types="node" />
/* The privacy scan: what the demo's output must not hold. A needle is a value
   taken from the build machine; a key is anything shaped like a Hatch API key. */
import { readdirSync, readFileSync, statSync } from 'node:fs'
import { join, relative } from 'node:path'

/** A real key is `hatch_ak_` and 32 letters and digits. Not the bare prefix: the
    docs the demo bundles show `hatch_ak_` and `hatch_ak_xxx...xxxx`. */
export const KEY_SHAPE = /hatch_ak_[A-Za-z0-9]{16,}/

export interface Leak {
  file: string
  /** The needle found, or `hatch_ak_…` for something shaped like a key. */
  found: string
}

function* filesUnder(dir: string): Generator<string> {
  for (const name of readdirSync(dir)) {
    const path = join(dir, name)
    if (statSync(path).isDirectory()) yield* filesUnder(path)
    else yield path
  }
}

/** Every file under `dir`, read as bytes, searched for each needle and for the key shape. */
export function findLeaks(dir: string, needles: string[]): Leak[] {
  const leaks: Leak[] = []
  for (const path of filesUnder(dir)) {
    const text = readFileSync(path).toString('latin1')
    const file = relative(dir, path)
    for (const needle of needles) {
      if (needle !== '' && text.includes(Buffer.from(needle).toString('latin1'))) leaks.push({ file, found: needle })
    }
    if (KEY_SHAPE.test(text)) leaks.push({ file, found: 'hatch_ak_…' })
  }
  return leaks
}
