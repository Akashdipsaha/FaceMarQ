import type { KioskPunch } from '@/api/faces'

/** A punch that waits to be sent. `at` is the server's time when `sure`, else what the device's clock said. */
export type Queued = Omit<KioskPunch, 'at'> & { at: number }

const DB = 'facemarq-kiosk'
let opening: Promise<IDBDatabase> | null = null
const db = () =>
  (opening ??= new Promise<IDBDatabase>((ok, no) => {
    const r = indexedDB.open(DB, 1)
    r.onupgradeneeded = () => ['keys', 'queue', 'kept'].forEach((n) => r.result.createObjectStore(n))
    r.onsuccess = () => ok(r.result)
    r.onerror = () => no(r.error)
  }))
async function on<T>(store: string, mode: IDBTransactionMode, work: (s: IDBObjectStore) => IDBRequest<T>): Promise<T> {
  const t = (await db()).transaction(store, mode, { durability: 'strict' })
  const r = work(t.objectStore(store))
  return new Promise((ok, no) => {
    t.oncomplete = () => ok(r.result)
    t.onerror = t.onabort = () => no(t.error)
  })
}

// The key stays inside the browser: pages can use it but never read it. Copying the files of the device is not enough.
let key: Promise<CryptoKey> | null = null
const secret = () =>
  (key ??= (async () => {
    const known = await on<CryptoKey | undefined>('keys', 'readonly', (s) => s.get('main'))
    if (known) return known
    const made = await crypto.subtle.generateKey({ name: 'AES-GCM', length: 256 }, false, ['encrypt', 'decrypt'])
    await on('keys', 'readwrite', (s) => s.put(made, 'main'))
    return made
  })())

type Sealed = { iv: Uint8Array<ArrayBuffer>; data: ArrayBuffer }
async function seal(value: unknown): Promise<Sealed> {
  const iv = crypto.getRandomValues(new Uint8Array(12))
  return { iv, data: await crypto.subtle.encrypt({ name: 'AES-GCM', iv }, await secret(), new TextEncoder().encode(JSON.stringify(value))) }
}
async function open<T>(s: Sealed | undefined): Promise<T | null> {
  if (!s) return null
  try {
    return JSON.parse(new TextDecoder().decode(await crypto.subtle.decrypt({ name: 'AES-GCM', iv: s.iv }, await secret(), s.data))) as T
  } catch {
    return null
  }
}

export const store = {
  async add(p: Queued) {
    const s = await seal(p)
    await on('queue', 'readwrite', (q) => q.put(s, p.key))
  },
  remove: (key: string) => on('queue', 'readwrite', (q) => q.delete(key)),
  count: () => on('queue', 'readonly', (q) => q.count()),
  async all(): Promise<Queued[]> {
    const list = await on<Sealed[]>('queue', 'readonly', (q) => q.getAll())
    return (await Promise.all(list.map((s) => open<Queued>(s)))).filter((p): p is Queued => !!p).sort((a, b) => a.at - b.at)
  },
  async keep(name: 'state' | 'people', value: unknown) {
    const s = await seal(value)
    await on('kept', 'readwrite', (q) => q.put(s, name))
  },
  async kept<T>(name: 'state' | 'people') {
    return open<T>(await on<Sealed | undefined>('kept', 'readonly', (q) => q.get(name)))
  },
  /** Forgets the people. Punches that were not sent stay: they belong to people who trust that they count. */
  forget: () => on('kept', 'readwrite', (q) => q.clear()),
}
