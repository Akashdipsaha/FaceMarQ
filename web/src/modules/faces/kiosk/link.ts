import type { KioskFace, KioskHello, KioskPeople, KioskResult, KioskState } from '@/api/faces'
import { ApiError, call } from '@/app/api'
import { fromText, LENGTH, toText } from '../engine/vector.ts'
import { type Queued, store } from './store.ts'

export type People = { version: string; names: Record<number, { name: string; blocked: boolean }>; owners: number[]; ids: number[]; vectors: Float32Array }
type Saved = { version: string; people: KioskPeople['people']; faces: KioskFace[] }
export type LinkView = {
  phase: 'starting' | 'unreachable' | 'unpaired' | 'ready'
  state: KioskState | null
  online: boolean
  queued: number
  people: People | null
  lastContact: number | null
  /** Seconds the device's clock is ahead of the server. */
  clockOff: number | null
}
/** What the page notices about itself and reports with every sign of life. */
export type Health = { frameTime: number | null; camera: boolean }

const EVERY = 30_000
const API = 'faces/kiosk'
const within = <T>(ms: number, p: Promise<T>) => Promise.race([p, new Promise<never>((_, no) => setTimeout(() => no(new ApiError('slow', 0)), ms))])
/** No network, or a server that is starting or being updated: worth trying again. */
const passing = (e: unknown) => !(e instanceof ApiError) || e.status === 0 || e.status >= 500 || e.status === 429

/** The connection to the server. Keeps state, people and unsent punches on the device, so that it works without a network. */
class Link {
  view: LinkView = { phase: 'starting', state: null, online: false, queued: 0, people: null, lastContact: null, clockOff: null }
  health: Health = { frameTime: null, camera: false }
  private watchers = new Set<() => void>()
  private timer = 0
  private started = false
  /** Server time minus the time since the page was opened. That one does not jump when somebody sets the clock. */
  private base: number | null = null
  private wall = 0
  private sending = false
  /** When somebody last punched here, so that coming back to the camera is no second punch without a network either. */
  private recent = new Map<number, number>()
  /** Not accepted by the server for a reason that trying again will not change. Kept, and tried again after a restart. */
  private stuck = new Set<string>()

  subscribe = (w: () => void) => (this.watchers.add(w), () => void this.watchers.delete(w))
  snapshot = () => this.view
  private set(v: Partial<LinkView>) {
    this.view = { ...this.view, ...v }
    this.watchers.forEach((w) => w())
  }

  // ---------------------------------------------------------------- time
  private sync(server: string) {
    this.base = Date.parse(server) - performance.now()
    this.wall = Date.now() - performance.now()
  }
  /** False until the clock was compared, and again when it jumped or the device slept. */
  get sure() {
    return this.base != null && Math.abs(Date.now() - performance.now() - this.wall) < 3000
  }
  now = () => (this.sure ? this.base! + performance.now() : Date.now())

  // --------------------------------------------------------------- start
  async start() {
    if (this.started) return
    this.started = true
    window.addEventListener('online', () => void this.beat())
    window.addEventListener('offline', () => this.set({ online: false }))
    document.addEventListener('visibilitychange', () => document.visibilityState === 'visible' && void this.beat())
    const waiting = await store.all().catch(() => [])
    for (const q of waiting) if (q.personId) this.recent.set(q.personId, q.at)
    this.set({ queued: waiting.length })
    await this.hello()
  }

  hello = async () => {
    clearTimeout(this.timer)
    try {
      const h = await within(6000, call<KioskHello>('GET', `${API}/state`))
      if (!h.paired) return void (await this.lost())
      await this.take(h.state!)
    } catch {
      if (this.view.phase !== 'ready') {
        const state = await store.kept<KioskState>('state')
        const people = state && (await store.kept<Saved>('people'))
        this.set(state ? { phase: 'ready', state, people: people ? ready(people) : null, online: false } : { phase: 'unreachable', online: false })
      }
    }
    this.timer = window.setTimeout(() => void this.beat(), this.view.phase === 'ready' ? (this.view.online ? 2000 : 10_000) : 5000)
  }

  private async lost() {
    await store.forget().catch(() => null)
    this.set({ phase: 'unpaired', state: null, people: null, online: true })
  }

  private async take(state: KioskState) {
    this.sync(state.now)
    this.set({ phase: 'ready', state, online: true, lastContact: Date.now(), clockOff: Math.round((Date.now() - Date.parse(state.now)) / 1000) })
    await store.keep('state', state).catch(() => null)
    if (this.view.people?.version !== state.people) await this.load(state.people)
    void this.flush()
  }

  beat = async () => {
    if (this.view.phase !== 'ready') return this.hello()
    clearTimeout(this.timer)
    try {
      const sent = performance.now()
      const state = await within(8000, call<KioskState>('POST', `${API}/beat`, { now: new Date().toISOString(), queued: this.view.queued, frameTime: this.health.frameTime, camera: this.health.camera, faces: this.view.people?.ids.length ?? 0 }))
      // a slow answer would set the clock wrong by its own delay
      if (performance.now() - sent < 3000 || !this.sure) await this.take(state)
      else this.set({ online: true, lastContact: Date.now() })
    } catch (e) {
      if (e instanceof ApiError && e.status === 401) return void (await this.lost())
      this.set({ online: false })
    }
    this.timer = window.setTimeout(() => void this.beat(), this.view.online ? EVERY : 10_000)
  }

  /** Only faces that are new here are fetched. */
  private async load(version: string) {
    const list = await call<KioskPeople>('GET', `${API}/people`)
    const before = this.view.people ?? ready((await store.kept<Saved>('people')) ?? { version: '', people: [], faces: [] })
    const have = new Map(before.ids.map((id, i) => [id, before.vectors.subarray(i * LENGTH, (i + 1) * LENGTH)]))
    const missing = list.people.flatMap((p) => p.faces).filter((id) => !have.has(id))
    for (let i = 0; i < missing.length; i += 500) for (const f of await call<KioskFace[]>('POST', `${API}/faces`, { ids: missing.slice(i, i + 500) })) have.set(f.id, fromText(f.vector))
    const ids = list.people.flatMap((p) => p.faces).filter((id) => have.has(id))
    const vectors = new Float32Array(ids.length * LENGTH)
    ids.forEach((id, i) => vectors.set(have.get(id)!, i * LENGTH))
    const people = shape(list.version || version, list.people, ids, vectors)
    this.set({ people })
    await store.keep('people', { version: people.version, people: list.people, faces: ids.map((id, i) => ({ id, vector: toText(vectors.subarray(i * LENGTH, (i + 1) * LENGTH)) })) } satisfies Saved).catch(() => null)
  }

  // ------------------------------------------------------------- pairing
  async pair(code: string, device: string) {
    await call('POST', `${API}/pair`, { code, device })
    this.set({ phase: 'starting' })
    await this.hello()
  }
  async leave() {
    await call('POST', `${API}/leave`)
    await this.lost()
  }

  // ------------------------------------------------------------- punches
  /**
   * Stores the punch first and then tells the server. Answers "kept" when the server cannot be reached; the punch is then sent
   * later with the time it has now.
   */
  async punch(p: Pick<Queued, 'personId' | 'vector' | 'number' | 'pin' | 'photo'>): Promise<KioskResult | 'kept'> {
    const before = p.personId ? this.recent.get(p.personId) : undefined
    if (!this.view.online && before && this.now() - before < 120_000 && this.now() >= before) return { key: '', answer: 'Repeat', name: null, at: local(before, this.view.state!.zone), direction: 'None' }
    const q: Queued = { ...p, key: crypto.randomUUID(), at: this.now(), sure: this.sure, kept: false }
    await store.add(q)
    await this.count()
    try {
      if (!this.view.online) throw new ApiError('', 0)
      const [r] = await within(5000, this.send([q]))
      await store.remove(q.key)
      await this.count()
      if (q.personId && r!.answer === 'Counted') this.recent.set(q.personId, q.at)
      return r!
    } catch (e) {
      await store.add({ ...q, kept: true })
      if (q.personId) this.recent.set(q.personId, q.at)
      if (e instanceof ApiError && e.status === 401) void this.beat()
      else if (passing(e)) this.set({ online: false })
      if (this.view.phase === 'ready') {
        clearTimeout(this.timer)
        this.timer = window.setTimeout(() => void this.beat(), 6000)
      }
      return 'kept'
    }
  }

  private count = async () => this.set({ queued: await store.count() })

  private send(list: Queued[]) {
    // The server takes off the difference between the two clocks. Times that are right already get it added first.
    const [now, real] = [Date.now(), this.now()]
    return call<KioskResult[]>('POST', `${API}/punches`, { now: new Date(now).toISOString(), punches: list.map((q) => ({ ...q, at: new Date(q.sure ? q.at + now - real : q.at).toISOString() })) })
  }

  /** Sends what is waiting, oldest first. Also what was interrupted by a restart. */
  flush = async () => {
    if (this.sending || !this.sure) return
    this.sending = true
    try {
      let size = 10
      for (;;) {
        const list = (await store.all()).filter((q) => !this.stuck.has(q.key) && (q.kept || this.now() - q.at > 20_000)).slice(0, size)
        if (!list.length) break
        try {
          for (const r of await this.send(list.map((q) => ({ ...q, kept: true })))) await store.remove(r.key)
          await this.count()
        } catch (e) {
          if (passing(e) || (e instanceof ApiError && e.status === 401)) {
            if (e instanceof ApiError && e.status !== 429) this.set({ online: false })
            break
          }
          // one of them is not accepted: send them one by one and keep the odd one
          if (list.length > 1) size = 1
          else this.stuck.add(list[0]!.key)
        }
      }
    } catch {
      // the store of the browser is busy; the next sign of life tries again
    } finally {
      this.sending = false
    }
  }
}

/** The way the server writes a time at the company: 2026-12-27T08:12:00 */
const local = (t: number, zone: string) => new Intl.DateTimeFormat('sv-SE', { timeZone: zone, dateStyle: 'short', timeStyle: 'medium' }).format(t).replace(' ', 'T')
const shape = (version: string, people: KioskPeople['people'], ids: number[], vectors: Float32Array): People => {
  const owner = new Map(people.flatMap((p) => p.faces.map((f) => [f, p.id] as const)))
  return { version, names: Object.fromEntries(people.map((p) => [p.id, { name: p.name, blocked: p.blocked }])), owners: ids.map((id) => owner.get(id)!), ids, vectors }
}
function ready(s: Saved): People {
  const vectors = new Float32Array(s.faces.length * LENGTH)
  s.faces.forEach((f, i) => vectors.set(fromText(f.vector), i * LENGTH))
  return shape(s.version, s.people, s.faces.map((f) => f.id), vectors)
}

export const link = new Link()
