// Draws the app icons (a pint glass on the accent colour) without any image library.
// Run with:  npm run icons     Output: public/icon-192.png and public/icon-512.png
import { deflateSync } from 'node:zlib'
import { mkdirSync, writeFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'

const here = dirname(fileURLToPath(import.meta.url))
const outDir = join(here, '..', 'public')

const ACCENT = [0x1e, 0x5c, 0x85]
const GLASS = [0xff, 0xff, 0xff]
const FOAM = [0xdc, 0xea, 0xf5]

/** Which colour is at (x, y) in unit coordinates. The drawing stays inside the central 60% so it survives masking. */
function colourAt(x, y) {
  const top = 0.28
  const bottom = 0.74
  if (y >= top && y <= bottom) {
    const t = (y - top) / (bottom - top)
    const halfWidth = 0.2 - 0.05 * t // wider at the top, like a pint glass
    if (Math.abs(x - 0.5) <= halfWidth) return y <= top + 0.1 ? FOAM : GLASS
  }
  return ACCENT
}

function crc32(buffer) {
  let crc = ~0
  for (const byte of buffer) {
    crc ^= byte
    for (let i = 0; i < 8; i++) crc = (crc >>> 1) ^ (0xedb88320 & -(crc & 1))
  }
  return ~crc >>> 0
}

function chunk(type, data) {
  const body = Buffer.concat([Buffer.from(type), data])
  const out = Buffer.alloc(body.length + 8)
  out.writeUInt32BE(data.length, 0)
  body.copy(out, 4)
  out.writeUInt32BE(crc32(body), body.length + 4)
  return out
}

function png(size) {
  const raw = Buffer.alloc((size * 3 + 1) * size)
  for (let y = 0; y < size; y++) {
    const row = y * (size * 3 + 1)
    raw[row] = 0 // no filter
    for (let x = 0; x < size; x++) {
      // 3 x 3 samples per pixel for smooth edges
      let r = 0, g = 0, b = 0
      for (let sy = 0; sy < 3; sy++) {
        for (let sx = 0; sx < 3; sx++) {
          const [cr, cg, cb] = colourAt((x + (sx + 0.5) / 3) / size, (y + (sy + 0.5) / 3) / size)
          r += cr; g += cg; b += cb
        }
      }
      raw[row + 1 + x * 3] = Math.round(r / 9)
      raw[row + 2 + x * 3] = Math.round(g / 9)
      raw[row + 3 + x * 3] = Math.round(b / 9)
    }
  }
  const header = Buffer.alloc(13)
  header.writeUInt32BE(size, 0)
  header.writeUInt32BE(size, 4)
  header[8] = 8 // bit depth
  header[9] = 2 // colour type: RGB
  return Buffer.concat([
    Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
    chunk('IHDR', header),
    chunk('IDAT', deflateSync(raw)),
    chunk('IEND', Buffer.alloc(0)),
  ])
}

mkdirSync(outDir, { recursive: true })
for (const size of [192, 512]) {
  writeFileSync(join(outDir, `icon-${size}.png`), png(size))
  console.log(`public/icon-${size}.png`)
}
