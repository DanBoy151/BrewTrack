// A stand-in for the Brewfather API for the end-to-end tests. It replays the sanitised fixtures in tests/fixtures/brewfather with the
// same paths, cursor paging and Basic authentication, and never touches the network. The tests steer it through /__control:
//   POST /__control   { "mode": "ok" | "down" | "unauthorized" | "ratelimit" }   how every call answers
//                     { "touch": { "id": "id-0050", "recipeName": "New name" } } edits a batch the way Brewfather does (new _rev)
//                     { "reset": true }                                           back to the fixtures, mode ok
//   GET  /__control/requests                                                      how many API calls have been served
//   GET  /__control/health                                                        for the compose healthcheck
import { createServer } from 'node:http'
import { readFileSync } from 'node:fs'

const FIXTURES = process.env.FIXTURES_DIR ?? '/fixtures'
const USER = process.env.STUB_USER ?? 'stub-user'
const KEY = process.env.STUB_KEY ?? 'stub-key'
const PORT = Number(process.env.PORT ?? 4010)

const load = (file) => JSON.parse(readFileSync(`${FIXTURES}/${file}`, 'utf8'))
let state

function reset() {
  state = {
    mode: 'ok',
    served: 0,
    batches: load('batches.json'),
    recipes: load('recipes.json'),
    inventory: Object.fromEntries(['fermentables', 'hops', 'miscs', 'yeasts'].map((t) => [t, load(`inventory-${t}.json`)])),
    readings: load('readings.json'),
  }
}
reset()

const json = (res, status, body, headers = {}) => {
  res.writeHead(status, { 'content-type': 'application/json', ...headers })
  res.end(JSON.stringify(body))
}

function page(all, query) {
  const limit = Number(query.get('limit') ?? 10)
  const after = query.get('start_after')
  const skip = after ? all.findIndex((x) => x._id === after) + 1 : 0
  return all.slice(skip, skip + limit)
}

async function body(req) {
  const chunks = []
  for await (const chunk of req) chunks.push(chunk)
  return chunks.length ? JSON.parse(Buffer.concat(chunks).toString('utf8')) : {}
}

createServer(async (req, res) => {
  const url = new URL(req.url, 'http://stub')

  if (url.pathname === '/__control/health') return json(res, 200, { ok: true })
  if (url.pathname === '/__control/requests') return json(res, 200, { served: state.served })
  if (url.pathname === '/__control' && req.method === 'POST') {
    const command = await body(req)
    if (command.reset) reset()
    if (command.mode) state.mode = command.mode
    if (command.touch) {
      const batch = state.batches.find((b) => b._id === command.touch.id)
      if (!batch) return json(res, 404, { error: 'no such batch' })
      if (command.touch.recipeName) batch.recipe.name = command.touch.recipeName
      batch._rev = `edited-${Math.random().toString(36).slice(2, 10)}`
      batch._timestamp_ms += 60_000
    }
    return json(res, 200, { mode: state.mode })
  }

  state.served++
  const auth = req.headers.authorization ?? ''
  const expected = `Basic ${Buffer.from(`${USER}:${KEY}`).toString('base64')}`
  if (state.mode === 'unauthorized' || auth !== expected) return json(res, 401, { error: 'unauthorized' })
  if (state.mode === 'down') return json(res, 503, { error: 'unavailable' })
  if (state.mode === 'ratelimit') return json(res, 429, { error: 'slow down' }, { 'retry-after': '2' })
  if (req.method !== 'GET') return json(res, 403, { error: 'read only' })

  const parts = url.pathname.split('/').filter(Boolean).slice(1)   // drop "v2"
  if (parts[0] === 'batches' && parts.length === 1) return json(res, 200, page(state.batches, url.searchParams))
  if (parts[0] === 'recipes' && parts.length === 1) return json(res, 200, page(state.recipes, url.searchParams))
  if (parts[0] === 'inventory' && state.inventory[parts[1]]) return json(res, 200, page(state.inventory[parts[1]], url.searchParams))
  if (parts[0] === 'batches' && parts[2] === 'readings' && state.batches.some((b) => b._id === parts[1])) return json(res, 200, state.readings[parts[1]] ?? [])
  return json(res, 404, { error: 'not found' })
}).listen(PORT, '0.0.0.0', () => console.log(`Brewfather stub listening on ${PORT}`))
