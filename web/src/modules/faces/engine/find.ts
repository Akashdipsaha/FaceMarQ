import type { Found, Picture } from './picture.ts'

/** YuNet looks at the picture in three grids of squares this wide. */
const STRIDES = [8, 16, 32]
const padded = (n: number) => (Math.floor((n - 1) / 32) + 1) * 32

/** The picture as the network wants it: planes of blue, green and red from 0 to 255, black added on the right and below. */
export function findInput({ data, width, height }: Picture) {
  const [w, h] = [padded(width), padded(height)]
  const plane = w * h
  const values = new Float32Array(3 * plane)
  for (let y = 0; y < height; y++)
    for (let x = 0, s = y * width * 4, d = y * w; x < width; x++, s += 4, d++) {
      values[d] = data[s + 2]!
      values[d + plane] = data[s + 1]!
      values[d + 2 * plane] = data[s]!
    }
  return { values, w, h }
}

const unit = (v: number) => Math.max(0, Math.min(1, v))

/** Faces in the network's answer, best first, each only once. */
export function findOutput(out: Record<string, Float32Array>, w: number, h: number, least: number): Found[] {
  const all: Found[] = []
  for (const s of STRIDES) {
    const [cols, rows] = [w / s, h / s]
    const [cls, obj, box, kps] = [out[`cls_${s}`]!, out[`obj_${s}`]!, out[`bbox_${s}`]!, out[`kps_${s}`]!]
    for (let i = 0; i < cols * rows; i++) {
      const score = Math.sqrt(unit(cls[i]!) * unit(obj[i]!))
      if (score < least) continue
      const [c, r] = [i % cols, Math.floor(i / cols)]
      const [bw, bh] = [Math.exp(box[i * 4 + 2]!) * s, Math.exp(box[i * 4 + 3]!) * s]
      const marks = Array.from({ length: 10 }, (_, n) => (kps[i * 10 + n]! + (n % 2 ? r : c)) * s)
      all.push({ x: (c + box[i * 4]!) * s - bw / 2, y: (r + box[i * 4 + 1]!) * s - bh / 2, w: bw, h: bh, marks, score })
    }
  }
  const kept: Found[] = []
  for (const f of all.sort((a, b) => b.score - a.score)) if (kept.every((k) => overlap(f, k) <= 0.3)) kept.push(f)
  return kept
}

function overlap(a: Found, b: Found): number {
  const w = Math.max(0, Math.min(a.x + a.w, b.x + b.w) - Math.max(a.x, b.x))
  const h = Math.max(0, Math.min(a.y + a.h, b.y + b.h) - Math.max(a.y, b.y))
  return (w * h) / (a.w * a.h + b.w * b.h - w * h)
}

/** The same face in a copy of the picture that is this many times as large. */
export const enlarge = (f: Found, by: number): Found => ({ x: f.x * by, y: f.y * by, w: f.w * by, h: f.h * by, marks: f.marks.map((v) => v * by), score: f.score })
