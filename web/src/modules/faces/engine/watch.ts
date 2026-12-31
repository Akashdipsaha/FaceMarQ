import type { Hit } from './gallery.ts'
import type { Trouble } from './quality.ts'
import { alike } from './vector.ts'

/** What one picture of the camera showed. */
export type Sight = {
  /** Milliseconds, only going forward. */
  t: number
  face: { x: number; y: number; size: number } | null
  /** Turned to the person's own left: above 0. */
  turn: number
  trouble: Trouble | 'many' | null
  /** From 0 (a picture of a person) to 1 (a person). */
  live?: number
  vector?: Float32Array
  hits?: [Hit | null, Hit | null]
}
export type Rules = { match: number; margin: number; live: boolean }

export type Seen =
  | { state: 'empty' | 'checking' | 'left' | 'right' | 'done' }
  | { state: 'hint'; trouble: Trouble | 'many' }
  | { state: 'known'; person: number; score: number; vector: Float32Array }
  | { state: 'unknown' | 'picture' }

const AGREE = 3
const GONE = 700
const median = (a: number[]) => [...a].sort((x, y) => x - y)[a.length >> 1]!

/**
 * Turns a row of pictures into one decision. Somebody is recognised when several pictures in a row agree, the next best person
 * is clearly further away, and it is a person and not a picture. If that last point is in doubt, the person is asked to turn
 * the head, which a photo cannot do. Knows nothing about cameras, clocks or networks, so every path can be tested.
 */
export class Watcher {
  private last: Sight | null = null
  private began = 0
  private usable = 0
  private votes: { person: number; score: number; vector: Float32Array }[] = []
  private lives: number[] = []
  private turns: number[] = []
  private ask: { way: 'left' | 'right'; since: number; from: number; streak: number; wrong: number; turned: boolean } | null = null
  private over: { vector: Float32Array; until: number; other: number; seen: Seen } | null = null
  private hint: { trouble: Trouble | 'many'; since: number } | null = null
  private said: Seen = { state: 'empty' }

  rules: Rules
  private pick: () => 'left' | 'right'
  constructor(rules: Rules, pick: () => 'left' | 'right' = () => (crypto.getRandomValues(new Uint8Array(1))[0]! & 1 ? 'left' : 'right')) {
    this.rules = rules
    this.pick = pick
  }

  update(o: Sight): Seen {
    return (this.said = this.next(o))
  }

  /** Forgets who was there, for example after somebody typed a number instead. */
  reset() {
    this.began = this.usable = 0
    this.votes = []
    this.lives = []
    this.turns = []
    this.ask = this.over = this.hint = null
  }

  private next(o: Sight): Seen {
    const before = this.last
    if (!o.face) {
      if (before && o.t - before.t < GONE) return this.said
      this.last = null
      this.reset()
      return { state: 'empty' }
    }
    this.last = o
    if (before?.face) {
      // another face in the place of the first one: somebody else came, or a photo is held up after a person passed the check
      const moved = Math.hypot(o.face.x - before.face.x, o.face.y - before.face.y) / before.face.size
      const grown = o.face.size / before.face.size
      if (moved > 0.8 || grown > 1.7 || grown < 0.58) this.reset()
    }

    if (this.over) {
      if (o.vector && !o.trouble) this.over.other = alike(o.vector, this.over.vector) < 0.3 ? this.over.other + 1 : 0
      if (this.over.other < 2 && o.t < this.over.until) return this.over.seen
      this.reset()
    }
    if (this.ask) return this.answer(o, this.ask)

    if (o.trouble) {
      if (this.hint?.trouble !== o.trouble) this.hint = { trouble: o.trouble, since: o.t }
      // a single blurred picture is nothing to talk about
      return o.t - this.hint.since > 350 ? { state: 'hint', trouble: o.trouble } : this.said.state === 'empty' ? { state: 'checking' } : this.said
    }
    this.hint = null
    if (!o.vector || !o.hits) return { state: 'checking' }

    this.began ||= o.t
    this.usable++
    this.turns.push(o.turn)
    if (o.live !== undefined) this.lives.push(o.live)
    const [first, second] = o.hits
    const clear = first && first.score >= this.rules.match && first.score - (second?.score ?? -1) >= this.rules.margin
    if (!clear || (this.votes.length && this.votes[0]!.person !== first.person)) this.votes = []
    if (clear) this.votes.push({ person: first.person, score: first.score, vector: o.vector })

    if (this.votes.length >= AGREE) {
      if (!this.rules.live) return this.known(o)
      if (this.lives.length < AGREE) return { state: 'checking' }
      const live = median(this.lives.slice(-7))
      if (live >= 0.8) return this.known(o)
      if (live <= 0.25) return this.end(o, { state: 'picture' }, 3500)
      this.ask = { way: this.pick(), since: o.t, from: median(this.turns), streak: 0, wrong: 0, turned: false }
      return { state: this.ask.way }
    }
    if (this.usable >= 7 && o.t - this.began > 2200) return this.end(o, { state: 'unknown' }, 4500)
    return { state: 'checking' }
  }

  private answer(o: Sight, ask: NonNullable<Watcher['ask']>): Seen {
    if (o.t - ask.since > 7000) return this.end(o, { state: 'picture' }, 3500)
    const moved = (o.turn - ask.from) * (ask.way === 'left' ? 1 : -1)
    if (!ask.turned) {
      ask.streak = moved > 0.28 ? ask.streak + 1 : 0
      ask.wrong = moved < -0.28 ? ask.wrong + 1 : 0
      if (ask.wrong >= 4) return this.end(o, { state: 'picture' }, 3500)
      if (ask.streak >= 2) ask.turned = true
      return { state: ask.way }
    }
    // back to the front, and still the same face
    if (o.trouble || !o.vector || Math.abs(o.turn - ask.from) > 0.18) return { state: 'checking' }
    if (alike(o.vector, this.votes.at(-1)!.vector) < 0.5) return this.end(o, { state: 'picture' }, 3500)
    return this.known(o)
  }

  private known(o: Sight): Seen {
    const best = this.votes.reduce((a, b) => (b.score > a.score ? b : a))
    return this.end(o, { state: 'known', person: best.person, score: best.score, vector: best.vector }, 120_000)
  }

  private end(o: Sight, seen: Seen, quiet: number): Seen {
    const vector = o.vector ?? this.votes.at(-1)?.vector ?? new Float32Array(128)
    this.reset()
    // what was said stays until the person leaves, so that nobody reads "punched" who is not
    this.over = { vector, until: o.t + quiet, other: 0, seen: seen.state === 'known' ? { state: 'done' } : seen }
    return seen
  }
}
