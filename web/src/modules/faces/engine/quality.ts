import { type Found, type Picture, SIDE } from './picture.ts'

export type Look = {
  /** Pixels between the eyes. */
  eyes: number
  /** Degrees the head leans to one side. */
  lean: number
  /** 0 looks straight ahead, above 0 the head is turned to the person's own left. Near 1 it is seen from the side. */
  turn: number
  /** Height of the nose between eyes (0) and mouth (1). */
  nod: number
  /** How much fine detail there is. Low when the picture is blurred. */
  sharp: number
  /** Brightness from 0 to 255, and how much it varies. */
  light: number
  contrast: number
}

/** What keeps a face from being used. In the order in which people are told. */
export type Trouble = 'far' | 'near' | 'edge' | 'dark' | 'bright' | 'turned' | 'blurred'

export function pose(m: readonly number[]): Pick<Look, 'eyes' | 'lean' | 'turn' | 'nod'> {
  const [rx, ry, lx, ly, nx, ny, ax, ay, bx, by] = m as [number, number, number, number, number, number, number, number, number, number]
  const [dx, dy] = [lx - rx, ly - ry]
  const eyes = Math.hypot(dx, dy) || 1e-6
  const [ux, uy] = [dx / eyes, dy / eyes]
  const [mx, my] = [(rx + lx) / 2, (ry + ly) / 2]
  const down = (x: number, y: number) => (y - my) * ux - (x - mx) * uy
  return { eyes, lean: (Math.atan2(dy, dx) * 180) / Math.PI, turn: (((nx - mx) * ux + (ny - my) * uy) / eyes) * 2, nod: down(nx, ny) / Math.max(down((ax + bx) / 2, (ay + by) / 2), 1e-6) }
}

/** Measured on the middle of the upright face, so that hair and background do not count. */
export function look(marks: readonly number[], face: Uint8Array): Look {
  const [S, X, Y] = [80, 16, 24]
  const g = new Float32Array(S * S)
  for (let y = 0; y < S; y++)
    for (let x = 0; x < S; x++) {
      const p = ((y + Y) * SIDE + x + X) * 3
      g[y * S + x] = 0.299 * face[p]! + 0.587 * face[p + 1]! + 0.114 * face[p + 2]!
    }
  let [sum, squares, edges, edgeSquares] = [0, 0, 0, 0]
  for (let i = 0; i < g.length; i++) ((sum += g[i]!), (squares += g[i]! ** 2))
  for (let y = 1; y < S - 1; y++)
    for (let x = 1; x < S - 1; x++) {
      const i = y * S + x
      const e = g[i - 1]! + g[i + 1]! + g[i - S]! + g[i + S]! - 4 * g[i]!
      edges += e
      edgeSquares += e * e
    }
  const n = S * S
  const inner = (S - 2) ** 2
  return { ...pose(marks), light: sum / n, contrast: Math.sqrt(Math.max(0, squares / n - (sum / n) ** 2)), sharp: edgeSquares / inner - (edges / inner) ** 2 }
}

export type Limits = { eyes: number; turn: number; sharp: number }
/** At a gate people walk by; when a face is stored it has to be better, because every later punch is compared with it. */
export const PASSING: Limits = { eyes: 34, turn: 0.45, sharp: 14 }
export const STORING: Limits = { eyes: 48, turn: 0.32, sharp: 24 }

export function trouble(p: Picture, f: Found, q: Look, want: Limits): Trouble | null {
  if (q.eyes < want.eyes) return 'far'
  if (f.h > p.height * 0.92 || f.w > p.width * 0.92) return 'near'
  // the box may stick out a little, the marks may not
  const m = f.marks
  for (let i = 0; i < 10; i += 2) if (m[i]! < 4 || m[i + 1]! < 4 || m[i]! > p.width - 4 || m[i + 1]! > p.height - 4) return 'edge'
  if (f.x < -f.w * 0.12 || f.y < -f.h * 0.12 || f.x + f.w > p.width + f.w * 0.12 || f.y + f.h > p.height + f.h * 0.12) return 'edge'
  if (q.light < 45 || q.contrast < 14) return 'dark'
  if (q.light > 225) return 'bright'
  if (Math.abs(q.turn) > want.turn || Math.abs(q.lean) > 28 || q.nod < 0.28 || q.nod > 0.86) return 'turned'
  if (q.sharp < want.sharp) return 'blurred'
  return null
}
