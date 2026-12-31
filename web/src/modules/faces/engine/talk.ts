import type { Trouble } from './quality.ts'
import type { Rules, Seen } from './watch.ts'

export type Net = 'yunet' | 'sface' | 'live27' | 'live40'
/** What the page asks of the worker, and what it gets back. */
export type Ask =
  | { do: 'load'; wasm: ArrayBuffer; nets: Partial<Record<Net, ArrayBuffer>> }
  | { do: 'rules'; rules: Rules }
  | { do: 'people'; owners: number[]; vectors: Float32Array }
  | { do: 'reset' }
  | { do: 'watch'; image: ImageBitmap; t: number; idle: boolean }
  | { do: 'study'; image: ImageBitmap }
  | { do: 'portrait'; image: ImageBitmap }
export type Answer = { id: number; value?: unknown; error?: string }

/** Parts of the picture from 0 to 1. */
export type Box = { x: number; y: number; w: number; h: number }
export type Watched = { seen: Seen; face: Box | null; portrait?: Blob; time: number }
/** One picture looked at for storing. There is a vector only when it is good enough. */
export type Studied = { faces: number; trouble: Trouble | null; turn?: number; quality?: number; box?: Box; vector?: Float32Array; portrait?: Blob }
