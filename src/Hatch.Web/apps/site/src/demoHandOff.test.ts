import { describe, expect, it } from 'vitest'
import { DEMO_PATH_PARAM as HATCH_PARAM, restoreDemoPath } from '../../hatch/src/demo/deepLink'
import { DEMO_PATH_PARAM, demoHandOff } from './demoHandOff'

const at = (pathname: string, search = '', hash = '') => ({ pathname, search, hash })

describe('demoHandOff', () => {
  it('names the parameter the demo reads', () => {
    expect(DEMO_PATH_PARAM).toBe(HATCH_PARAM)
  })

  it('hands a page under demo/ to the demo, carrying the whole address', () => {
    expect(demoHandOff(at('/project/demo/issues/HA-1'), '/project/')).toBe(
      `/project/demo/?demo-path=${encodeURIComponent('/project/demo/issues/HA-1')}`,
    )
    expect(demoHandOff(at('/demo/docs/x', '?a=1', '#h'), '/')).toBe(
      `/demo/?demo-path=${encodeURIComponent('/demo/docs/x?a=1#h')}`,
    )
  })

  it('round-trips: what the demo restores is the address that was typed', () => {
    const typed = at('/project/demo/issues/HA-1', '?tab=a&b=c d', '#comment-2')
    const to = demoHandOff(typed, '/project/')!
    const search = to.slice(to.indexOf('?'))
    const calls: unknown[][] = []
    restoreDemoPath({ search }, { replaceState: (...args: unknown[]) => calls.push(args) }, '/project/demo/')
    expect(calls[0][2]).toBe(typed.pathname + typed.search + typed.hash)
  })

  it('leaves a path outside demo/ to the 404 page', () => {
    expect(demoHandOff(at('/project/nope'), '/project/')).toBeNull()
    expect(demoHandOff(at('/nope'), '/')).toBeNull()
    expect(demoHandOff(at('/demo'), '/')).toBeNull()
  })

  it('leaves a prefix lookalike alone', () => {
    expect(demoHandOff(at('/projectx/demo/a'), '/project/')).toBeNull()
    expect(demoHandOff(at('/project/demox/a'), '/project/')).toBeNull()
  })

  it('leaves a missing asset (a dotted last segment) to the 404 page', () => {
    expect(demoHandOff(at('/project/demo/assets/missing.js'), '/project/')).toBeNull()
    expect(demoHandOff(at('/project/demo/favicon.svg'), '/project/')).toBeNull()
  })

  it('does not hand over twice, so a build with no demo cannot loop', () => {
    expect(demoHandOff(at('/project/demo/issues/HA-1', '?demo-path=%2Fx'), '/project/')).toBeNull()
  })
})
