// Keeps the terminal page, its pictures and the recognition networks on the device, so that it starts without a network.
// It looks after /kiosk only. Answers of the API are never kept: they are about people.
const APP = 'facemarq-kiosk-'
const MODELS = 'facemarq-models'
const PAGE = '/kiosk'

self.addEventListener('install', () => self.skipWaiting())
self.addEventListener('activate', (e) => e.waitUntil(self.clients.claim()))

// one store per version of the page; the one before stays until the new one has proved itself
let current
const store = async () => (current ??= (await versions()).at(-1) ?? `${APP}0`)
const versions = async () => (await caches.keys()).filter((k) => k.startsWith(APP)).sort((a, b) => Number(a.slice(APP.length)) - Number(b.slice(APP.length)))
const keep = async (request, answer) => (await caches.open(await store())).put(request, answer)

async function page(request) {
  let answer
  try {
    answer = await fetch(request, { signal: AbortSignal.timeout(5000) })
    if (!answer.ok) throw new Error()
  } catch {
    return (await (await caches.open(await store())).match(PAGE)) ?? (await caches.match(PAGE)) ?? answer ?? Response.error()
  }
  const text = await answer.clone().text()
  const known = await (await caches.open(await store())).match(PAGE)
  if (known && (await known.text()) !== text) {
    current = APP + Date.now()
    const old = (await versions()).slice(0, -1)
    await Promise.all(old.map((k) => caches.delete(k)))
  }
  await keep(PAGE, answer.clone())
  return answer
}

/** Files whose name changes with their content never have to be asked for twice. */
async function fixed(request) {
  const mine = await caches.open(await store())
  const here = await mine.match(request)
  if (here) return here
  const before = await caches.match(request)
  if (before) {
    await mine.put(request, before.clone())
    return before
  }
  const answer = await fetch(request)
  if (answer.ok) await mine.put(request, answer.clone())
  return answer
}

async function model(request) {
  const models = await caches.open(MODELS)
  const here = await models.match(request)
  if (here) return here
  const answer = await fetch(request)
  if (answer.ok) {
    // an older version of the same network is of no use any more
    await models.delete(request, { ignoreSearch: true })
    await models.put(request, answer.clone())
  }
  return answer
}

async function fresh(request) {
  try {
    const answer = await fetch(request)
    if (answer.ok) await keep(request, answer.clone())
    return answer
  } catch {
    return (await caches.match(request)) ?? Response.error()
  }
}

self.addEventListener('fetch', (e) => {
  const { request } = e
  const url = new URL(request.url)
  if (request.method !== 'GET' || url.origin !== location.origin || url.pathname.startsWith('/api/')) return
  e.respondWith(request.mode === 'navigate' ? page(request) : url.pathname.startsWith('/models/') ? model(request) : url.pathname.startsWith('/assets/') ? fixed(request) : fresh(request))
})
