/// <reference types="node" />
import { mkdirSync, mkdtempSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { describe, expect, it } from 'vitest'
import { findLeaks } from './leaks'

function scratch(files: Record<string, string | Uint8Array>): string {
  const dir = mkdtempSync(join(tmpdir(), 'hatch-leaks-'))
  for (const [name, content] of Object.entries(files)) {
    const path = join(dir, name)
    mkdirSync(join(path, '..'), { recursive: true })
    writeFileSync(path, content)
  }
  return dir
}

describe('findLeaks', () => {
  it('finds nothing in a clean folder', () => {
    expect(findLeaks(scratch({ 'a.html': 'nothing here', 'b/c.js': 'let x = 1' }), ['sentinel-value-1'])).toEqual([])
  })

  it('reports a needle, in a nested file, with the file and the needle', () => {
    const dir = scratch({ 'a.html': 'fine', 'b/c.js': 'x = "sentinel-value-1"' })
    expect(findLeaks(dir, ['sentinel-value-1', 'sentinel-value-2'])).toEqual([
      { file: join('b', 'c.js'), found: 'sentinel-value-1' },
    ])
  })

  it('reads bytes, so a needle in a binary file is found', () => {
    const bytes = Buffer.concat([Buffer.from([0, 255, 1]), Buffer.from('sentinel-value-1'), Buffer.from([0])])
    expect(findLeaks(scratch({ 'icon.png': bytes }), ['sentinel-value-1'])).toHaveLength(1)
  })

  it('reports a key-shaped value', () => {
    const key = `hatch_ak_${'A1b2'.repeat(8)}`
    expect(findLeaks(scratch({ 'a.js': `k="${key}"` }), [])).toEqual([{ file: 'a.js', found: 'hatch_ak_…' }])
  })

  it('does not report the bare prefix or the placeholders the docs show', () => {
    const docs = 'Bearer `hatch_ak_`, shaped hatch_ak_..., like hatch_ak_xxx...xxxx or hatch_ak_… and a short hatch_ak_abc12'
    expect(findLeaks(scratch({ 'docs.js': docs }), [])).toEqual([])
  })

  it('reports a key one character short of a real key as not a key, and a full one as a key', () => {
    expect(findLeaks(scratch({ 'a.js': `hatch_ak_${'a'.repeat(15)}` }), [])).toEqual([])
    expect(findLeaks(scratch({ 'a.js': `hatch_ak_${'a'.repeat(32)}` }), [])).toHaveLength(1)
  })
})
