/** Pixels as a canvas gives them: red, green, blue, alpha, row by row. */
export type Picture = { data: Uint8ClampedArray | Uint8Array; width: number; height: number }

/**
 * A face found in a picture, in its pixels. `marks` holds x and y of the right eye, left eye, nose tip, right and left corner
 * of the mouth. Right and left are those of the person, so the right eye is on the left side of a picture that is not mirrored.
 */
export type Found = { x: number; y: number; w: number; h: number; marks: number[]; score: number }

type Affine = [number, number, number, number, number, number]

/** Where the five marks have to be in the 112 by 112 picture the recognition network was trained with. */
const PLACE = [38.2946, 51.6963, 73.5318, 51.5014, 56.0252, 71.7366, 41.5493, 92.3655, 70.7299, 92.2041]
export const SIDE = 112

/** Turns, scales and moves the picture so that the marks come as close as possible to their places. Three bytes per pixel. */
export function upright(p: Picture, marks: readonly number[]): Uint8Array {
  const [a, b, tx, c, d, ty] = inverse(fit(marks))
  const { data, width: W, height: H } = p
  const out = new Uint8Array(SIDE * SIDE * 3)
  for (let y = 0, o = 0; y < SIDE; y++)
    for (let x = 0; x < SIDE; x++, o += 3) {
      const sx = a * x + b * y + tx
      const sy = c * x + d * y + ty
      const ix = Math.floor(sx)
      const iy = Math.floor(sy)
      const fx = sx - ix
      const fy = sy - iy
      if (ix < -1 || iy < -1 || ix >= W || iy >= H) continue
      // what lies outside the picture counts as black
      const left = ix >= 0
      const right = ix + 1 < W
      const above = iy >= 0
      const below = iy + 1 < H
      const at = (iy * W + ix) * 4
      for (let k = 0; k < 3; k++) {
        const p00 = left && above ? data[at + k]! : 0
        const p01 = right && above ? data[at + 4 + k]! : 0
        const p10 = left && below ? data[at + W * 4 + k]! : 0
        const p11 = right && below ? data[at + W * 4 + 4 + k]! : 0
        const top = p00 + fx * (p01 - p00)
        out[o + k] = Math.round(top + fy * (p10 + fx * (p11 - p10) - top))
      }
    }
  return out
}

/** The turn, scale and shift with the smallest squared distance, in closed form. */
function fit(m: readonly number[]): Affine {
  let [sx, sy, dx, dy] = [0, 0, 0, 0]
  for (let i = 0; i < 10; i += 2) ((sx += m[i]! / 5), (sy += m[i + 1]! / 5), (dx += PLACE[i]! / 5), (dy += PLACE[i + 1]! / 5))
  let [along, across, size] = [0, 0, 0]
  for (let i = 0; i < 10; i += 2) {
    const [px, py, qx, qy] = [m[i]! - sx, m[i + 1]! - sy, PLACE[i]! - dx, PLACE[i + 1]! - dy]
    along += px * qx + py * qy
    across += px * qy - py * qx
    size += px * px + py * py
  }
  const [a, b] = [along / size, across / size]
  return [a, -b, dx - a * sx + b * sy, b, a, dy - b * sx - a * sy]
}

function inverse([a, b, tx, c, d, ty]: Affine): Affine {
  const det = a * d - b * c
  const [ia, ib, ic, id] = [d / det, -b / det, -c / det, a / det]
  return [ia, ib, -(ia * tx + ib * ty), ic, id, -(ic * tx + id * ty)]
}
