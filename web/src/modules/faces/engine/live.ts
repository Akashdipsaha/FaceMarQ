import type { Found, Picture } from './picture.ts'

const SIZE = 80

/** The part of the picture around the face, as much larger than the face as `scale` says, moved back inside if it sticks out. */
function around({ width: W, height: H }: Picture, f: Found, scale: number): [number, number, number, number] {
  const s = Math.min((H - 1) / f.h, (W - 1) / f.w, scale)
  const [w, h] = [f.w * s, f.h * s]
  const l = Math.max(0, Math.min(W - 1 - w, f.x + f.w / 2 - w / 2))
  const t = Math.max(0, Math.min(H - 1 - h, f.y + f.h / 2 - h / 2))
  return [Math.trunc(l), Math.trunc(t), Math.trunc(l + w), Math.trunc(t + h)]
}

/**
 * What tells a person from a picture of one: the face with its surroundings, 80 by 80, as planes of blue, green and red.
 * With red first the network takes photos for people.
 */
export function liveInput(p: Picture, f: Found, scale: number): Float32Array {
  const [l, t, r, b] = around(p, f, scale)
  const [w, h] = [r - l + 1, b - t + 1]
  const out = new Float32Array(3 * SIZE * SIZE)
  const spot = (i: number, size: number): [number, number, number] => {
    const s = ((i + 0.5) * size) / SIZE - 0.5
    const a = Math.floor(s)
    return a < 0 ? [0, Math.min(1, size - 1), 0] : a >= size - 1 ? [size - 1, size - 1, 0] : [a, a + 1, s - a]
  }
  for (let y = 0; y < SIZE; y++) {
    const [y0, y1, fy] = spot(y, h)
    for (let x = 0; x < SIZE; x++) {
      const [x0, x1, fx] = spot(x, w)
      const at = (cx: number, cy: number) => ((t + cy) * p.width + l + cx) * 4
      const [a, b2, c, d] = [at(x0, y0), at(x1, y0), at(x0, y1), at(x1, y1)]
      for (let k = 0; k < 3; k++) {
        const s = 2 - k
        const top = p.data[a + s]! + fx * (p.data[b2 + s]! - p.data[a + s]!)
        const low = p.data[c + s]! + fx * (p.data[d + s]! - p.data[c + s]!)
        out[k * SIZE * SIZE + y * SIZE + x] = Math.round(top + fy * (low - top))
      }
    }
  }
  return out
}
