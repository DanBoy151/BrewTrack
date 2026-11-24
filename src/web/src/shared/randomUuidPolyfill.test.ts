import { describe, expect, it } from 'vitest'
import { installRandomUuidPolyfill } from './randomUuidPolyfill'

describe('installRandomUuidPolyfill', () => {
  it('adds a working randomUUID when the browser does not provide one (insecure origin)', () => {
    const insecure = { getRandomValues: (a: Uint8Array) => globalThis.crypto.getRandomValues(a) } as unknown as Crypto
    installRandomUuidPolyfill(insecure)
    const a = insecure.randomUUID()
    expect(a).toMatch(/^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/)
    expect(insecure.randomUUID()).not.toBe(a)
  })

  it('leaves a native randomUUID alone', () => {
    const native = () => 'native'
    const target = { randomUUID: native, getRandomValues: () => new Uint8Array(16) } as unknown as Crypto
    installRandomUuidPolyfill(target)
    expect(target.randomUUID).toBe(native)
  })
})
