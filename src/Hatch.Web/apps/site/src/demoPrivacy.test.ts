/// <reference types="node" />
/* The demo is published to the open web, so nothing about the machine that
   built it may be in it: no key, no HATCH_* value, no git identity or remote.

   The build runs with a sentinel for each of those set, and the scan looks for
   every one in the output. Git config comes from the environment
   (GIT_CONFIG_COUNT and its pairs), which outranks the repository's own, so the
   check holds on a machine with none of it set. All hosts are reserved
   `.invalid` names. The scan is then shown to work, by planting a value and a
   key in the built page and expecting both to be found. */
import { appendFileSync, readdirSync, readFileSync, statSync, writeFileSync } from 'node:fs'
import { join } from 'node:path'
import { beforeAll, describe, expect, it } from 'vitest'
import { DEMO_PATH_PARAM } from './demoHandOff'
import { buildSiteWithDemo } from './testing/buildSite'
import { findLeaks } from './testing/leaks'
import { attrValues } from './testing/html'

type Site = Awaited<ReturnType<typeof buildSiteWithDemo>>

const KEY = `hatch_ak_${'Q7x2'.repeat(8)}`

const SENTINELS: Record<string, string> = {
  HATCH_BASE: 'https://sentinel-board.invalid/base',
  HATCH_KEY: KEY,
  HATCH_REVISION: 'sentinel-revision-0a1b2c3d4e5f',
  HATCH_SEQUENCE: 'sentinel-sequence-90817',
  HATCH_SETUP_GUIDE: 'https://sentinel-guide.invalid/setup',
  HATCH_SENTINEL_OTHER: 'sentinel-other-value-5566',
  GITHUB_REPOSITORY: 'sentinel-owner/sentinel-repository',
  GITHUB_SERVER_URL: 'https://sentinel-forge.invalid',
}

const GIT: Record<string, string> = {
  GIT_CONFIG_COUNT: '3',
  GIT_CONFIG_KEY_0: 'user.name',
  GIT_CONFIG_VALUE_0: 'Sentinel Config Person',
  GIT_CONFIG_KEY_1: 'user.email',
  GIT_CONFIG_VALUE_1: 'sentinel-config@sentinel-mail.invalid',
  GIT_CONFIG_KEY_2: 'remote.origin.url',
  GIT_CONFIG_VALUE_2: 'git@sentinel-git.invalid:sentinel/remote.git',
  GIT_AUTHOR_NAME: 'Sentinel Author Person',
  GIT_AUTHOR_EMAIL: 'sentinel-author@sentinel-mail.invalid',
  GIT_COMMITTER_NAME: 'Sentinel Committer Person',
  GIT_COMMITTER_EMAIL: 'sentinel-committer@sentinel-mail.invalid',
}

const NEEDLES = [...Object.values(SENTINELS), ...Object.values(GIT).filter((value) => value.length >= 12)]

function count(dir: string): number {
  return readdirSync(dir).reduce((sum, name) => {
    const path = join(dir, name)
    return sum + (statSync(path).isDirectory() ? count(path) : 1)
  }, 0)
}

let site: Site

beforeAll(async () => {
  site = await buildSiteWithDemo({ ...SENTINELS, ...GIT, base_path: '/project' })
})

describe('the demo built on a machine full of sentinels', () => {
  it('is not empty, so the scan cannot pass on nothing', () => {
    const files = readdirSync(join(site.dir, 'demo'))
    expect(files).toContain('index.html')
    expect(count(join(site.dir, 'demo'))).toBeGreaterThan(5)
  })

  it('holds none of the sentinels and no key', () => {
    expect(findLeaks(join(site.dir, 'demo'), NEEDLES)).toEqual([])
  })

  it('finds a planted sentinel and a planted key', () => {
    const page = join(site.dir, 'demo', 'index.html')
    const original = readFileSync(page)
    try {
      appendFileSync(page, `\n<!-- ${SENTINELS.HATCH_REVISION} -->\n<!-- ${KEY} -->\n`)
      const found = findLeaks(join(site.dir, 'demo'), NEEDLES).map((leak) => leak.found)
      expect(found).toContain(SENTINELS.HATCH_REVISION)
      expect(found).toContain(KEY)
    } finally {
      // Put the page back, for the tests that read it after this one.
      writeFileSync(page, original)
    }
  })
})

describe('the demo under base_path=/project', () => {
  it('addresses its own files under /project/demo/', () => {
    const html = site.read('demo/index.html')
    const refs = [...attrValues(html, 'src'), ...attrValues(html, 'href')].filter((ref) => ref.startsWith('/'))
    expect(refs.length).toBeGreaterThan(0)
    for (const ref of refs) expect(ref.startsWith('/project/demo/'), ref).toBe(true)
  })
})

describe('the hand-off from the 404 page', () => {
  it('still says page not found', () => {
    expect(site.read('404.html')).toContain('Page not found')
  })

  it('runs a script that knows the parameter, and the demo reads the same one', () => {
    const scripts = (file: string, prefix: string): string[] =>
      attrValues(site.read(file), 'src').filter((src) => src.endsWith('.js')).map((src) => src.slice(prefix.length))
    const fromNotFound = scripts('404.html', '/project/').map((file) => site.read(file))
    expect(fromNotFound.length).toBeGreaterThan(0)
    expect(fromNotFound.some((code) => code.includes(DEMO_PATH_PARAM))).toBe(true)
    const fromDemo = scripts('demo/index.html', '/project/').map((file) => site.read(file))
    expect(fromDemo.some((code) => code.includes(DEMO_PATH_PARAM))).toBe(true)
  })
})
