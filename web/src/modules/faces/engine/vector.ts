import { SIDE } from './picture.ts'

/** Name of the network that made a vector. Vectors of different networks cannot be compared. */
export const MODEL = 'sface-2021dec'
export const LENGTH = 128

/** An upright face as planes of red, green and blue from 0 to 255. The network does the rest of the preparation itself. */
export function vectorInput(face: Uint8Array): Float32Array {
  const n = SIDE * SIDE
  const values = new Float32Array(3 * n)
  for (let i = 0, p = 0; i < n; i++, p += 3) ((values[i] = face[p]!), (values[i + n] = face[p + 1]!), (values[i + 2 * n] = face[p + 2]!))
  return values
}

/** The same direction with length one, so that two faces are compared with `alike`. */
export function normal(v: ArrayLike<number>): Float32Array {
  const a = Float32Array.from(v)
  const size = Math.hypot(...a) || 1
  return a.map((x) => x / size)
}

/** From -1 to 1. Two pictures of one person are usually above 0.4, those of two people around 0. */
export function alike(a: Float32Array, b: Float32Array): number {
  let s = 0
  for (let i = 0; i < a.length; i++) s += a[i]! * b[i]!
  return s
}

export const toText = (v: Float32Array) => btoa(String.fromCharCode(...new Uint8Array(v.buffer, v.byteOffset, v.byteLength)))
export const fromText = (s: string) => new Float32Array(Uint8Array.from(atob(s), (c) => c.charCodeAt(0)).buffer)
