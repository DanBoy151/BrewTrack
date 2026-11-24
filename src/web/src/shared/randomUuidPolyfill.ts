/**
 * crypto.randomUUID() only exists on secure origins (HTTPS or localhost). BrewTrack is normally opened over plain HTTP
 * on a home network (http://192.168.x.x), where it is undefined and every save would fail before sending a request.
 * crypto.getRandomValues() is available everywhere, so build a version 4 UUID from it.
 */
export function installRandomUuidPolyfill(target: Crypto = globalThis.crypto): void {
  if (typeof target.randomUUID === 'function') return
  target.randomUUID = (() => {
    const bytes = target.getRandomValues(new Uint8Array(16))
    bytes[6] = (bytes[6] & 0x0f) | 0x40
    bytes[8] = (bytes[8] & 0x3f) | 0x80
    const hex = Array.from(bytes, (b) => b.toString(16).padStart(2, '0'))
    return `${hex.slice(0, 4).join('')}-${hex.slice(4, 6).join('')}-${hex.slice(6, 8).join('')}-${hex.slice(8, 10).join('')}-${hex.slice(10).join('')}`
  }) as Crypto['randomUUID']
}
