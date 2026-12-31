import * as ort from 'onnxruntime-web/wasm'
import { enlarge, findInput, findOutput } from './find.ts'
import { Gallery } from './gallery.ts'
import { liveInput } from './live.ts'
import type { Found, Picture } from './picture.ts'
import { SIDE, upright } from './picture.ts'
import { look, PASSING, STORING, trouble } from './quality.ts'
import type { Answer, Ask, Net, Studied, Watched } from './talk.ts'
import { LENGTH, normal, vectorInput } from './vector.ts'
import { Watcher } from './watch.ts'

// Everything runs on this device. The page fetches the engine and the networks and hands them over, see engine.ts.
ort.env.wasm.numThreads = self.crossOriginIsolated ? Math.min(4, navigator.hardwareConcurrency || 1) : 1
ort.env.logLevel = 'error'

const nets: Partial<Record<Net, ort.InferenceSession>> = {}

const run = async (name: Net, values: Float32Array, dims: number[]) => {
  const net = nets[name]!
  const out = await net.run({ [net.inputNames[0]!]: new ort.Tensor('float32', values, dims) })
  return Object.fromEntries(Object.entries(out).map(([k, v]) => [k, v.data as Float32Array]))
}

const large = new OffscreenCanvas(1, 1)
const small = new OffscreenCanvas(1, 1)
/** The picture on a canvas, no longer on its longer side than `most`. */
function draw(canvas: OffscreenCanvas, image: ImageBitmap, most: number): Picture {
  const scale = Math.min(1, most / Math.max(image.width, image.height))
  const [w, h] = [Math.round(image.width * scale), Math.round(image.height * scale)]
  if (canvas.width !== w || canvas.height !== h) ((canvas.width = w), (canvas.height = h))
  const pen = canvas.getContext('2d', { willReadFrequently: true })!
  pen.drawImage(image, 0, 0, w, h)
  return pen.getImageData(0, 0, w, h)
}

async function find(p: Picture): Promise<Found[]> {
  const { values, w, h } = findInput(p)
  return findOutput(await run('yunet', values, [1, 3, h, w]), w, h, 0.7).sort((a, b) => b.w * b.h - a.w * a.h)
}
const vectorOf = async (face: Uint8Array) => normal((await run('sface', vectorInput(face), [1, 3, SIDE, SIDE])).fc1!)
/** Two networks look at the face, one closer and one with more of what is around it. Class 1 is a person. */
async function liveness(p: Picture, f: Found) {
  const a = await run('live27', liveInput(p, f, 2.7), [1, 3, 80, 80])
  const b = await run('live40', liveInput(p, f, 4), [1, 3, 80, 80])
  return (a.prob![1]! + b.prob![1]!) / 2
}

/** The face with a little around it, as a small JPEG. */
async function portrait(f: Found | null, side: number): Promise<Blob> {
  const { width, height } = large
  const size = f ? Math.min(width, height, Math.max(f.w, f.h) * 1.9) : Math.min(width, height)
  const [cx, cy] = f ? [f.x + f.w / 2, f.y + f.h / 2] : [width / 2, height / 2]
  const [x, y] = [Math.max(0, Math.min(width - size, cx - size / 2)), Math.max(0, Math.min(height - size, cy - size / 2))]
  const out = new OffscreenCanvas(side, side)
  const pen = out.getContext('2d')!
  pen.imageSmoothingQuality = 'high'
  pen.drawImage(large, x, y, size, size, 0, 0, side, side)
  return out.convertToBlob({ type: 'image/jpeg', quality: 0.82 })
}

let watcher = new Watcher({ match: 1, margin: 0, live: true })
let gallery = new Gallery([])

async function watch(image: ImageBitmap, t: number, idle: boolean): Promise<Watched> {
  const start = performance.now()
  const p = draw(large, image, 640)
  const s = draw(small, image, 320)
  const faces = (await find(s)).map((f) => enlarge(f, p.width / s.width)).filter((f) => f.w > 36)
  const f = faces[0]
  const done = (seen: Watched['seen'], blob?: Blob): Watched => ({ seen, face: f ? { x: f.x / p.width, y: f.y / p.height, w: f.w / p.width, h: f.h / p.height } : null, portrait: blob, time: performance.now() - start })
  if (!f || (idle && f.w < 60)) return done(watcher.update({ t, face: null, turn: 0, trouble: null }))
  const face = upright(p, f.marks)
  const q = look(f.marks, face)
  const next = faces[1]
  const wrong = next && next.w * next.h > f.w * f.h * 0.72 ? 'many' : trouble(p, f, q, PASSING)
  const vector = wrong ? undefined : await vectorOf(face)
  const seen = watcher.update({
    t,
    face: { x: f.x + f.w / 2, y: f.y + f.h / 2, size: Math.max(f.w, f.h) },
    turn: q.turn,
    trouble: wrong,
    live: !wrong && watcher.rules.live ? await liveness(p, f) : undefined,
    vector,
    hits: vector && gallery.search(vector),
  })
  return done(seen, seen.state === 'known' ? await portrait(f, 320) : undefined)
}

/** For storing, more detail is worth the time: faces are looked for on a small copy and measured on the large one. */
async function study(image: ImageBitmap): Promise<Studied> {
  const p = draw(large, image, 1280)
  const s = draw(small, image, 640)
  const faces = (await find(s)).map((f) => enlarge(f, p.width / s.width))
  const f = faces[0]
  if (!f) return { faces: 0, trouble: null }
  const face = upright(p, f.marks)
  const q = look(f.marks, face)
  // a second face only disturbs when it is large enough to be mixed up with the first
  const others = faces.filter((x) => x.w * x.h > f.w * f.h * 0.3).length
  const wrong = trouble(p, f, { ...q, turn: 0 }, STORING)
  const good = others === 1 && !wrong
  return {
    faces: others,
    trouble: wrong,
    turn: q.turn,
    // from 0 to 1: size, sharpness and how straight the face is
    quality: Math.min(1, q.eyes / 90) * 0.4 + Math.min(1, q.sharp / 160) * 0.35 + (1 - Math.min(1, Math.abs(q.turn))) * 0.25,
    box: { x: f.x / p.width, y: f.y / p.height, w: f.w / p.width, h: f.h / p.height },
    vector: good ? await vectorOf(face) : undefined,
    portrait: good ? await portrait(f, 480) : undefined,
  }
}

async function answer(a: Ask): Promise<unknown> {
  switch (a.do) {
    case 'load':
      ort.env.wasm.wasmBinary ??= a.wasm
      for (const [name, bytes] of Object.entries(a.nets)) nets[name as Net] ??= await ort.InferenceSession.create(new Uint8Array(bytes), { executionProviders: ['wasm'], graphOptimizationLevel: 'all' })
      return
    case 'rules':
      watcher.rules = a.rules
      return
    case 'people':
      gallery = new Gallery(a.owners.map((person, i) => ({ person, vector: a.vectors.subarray(i * LENGTH, (i + 1) * LENGTH) })))
      return
    case 'reset':
      watcher.reset()
      return
    case 'watch':
      try {
        return await watch(a.image, a.t, a.idle)
      } finally {
        a.image.close()
      }
    case 'study':
      try {
        return await study(a.image)
      } finally {
        a.image.close()
      }
    case 'portrait':
      draw(large, a.image, 640)
      a.image.close()
      return portrait((await find(draw(small, await createImageBitmap(large), 320))).map((f) => enlarge(f, large.width / small.width))[0] ?? null, 320)
  }
}

// one after the other: they share the canvases
let line = Promise.resolve()
self.onmessage = ({ data }: MessageEvent<{ id: number; ask: Ask }>) => {
  line = line.then(async () => {
    let reply: Answer
    try {
      reply = { id: data.id, value: await answer(data.ask) }
    } catch (e) {
      reply = { id: data.id, error: e instanceof Error ? e.message : 'unknown' }
    }
    self.postMessage(reply)
  })
}
