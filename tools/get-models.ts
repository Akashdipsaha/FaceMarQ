/**
 * Fetches the networks behind face recognition into web/public/models.
 *   node tools/get-models.ts                 download from their makers
 *   node tools/get-models.ts --from <dir>    take the downloads from a folder, for a computer without internet
 * Every download and every result is compared with a known SHA-256, so nothing else can slip in.
 *
 *   yunet.onnx       finds faces                   MIT         OpenCV model zoo
 *   sface.onnx       face to 128 numbers           Apache-2.0  OpenCV model zoo, stored in half precision
 *   live27.onnx      person or picture, close      Apache-2.0  MiniVision Silent-Face-Anti-Spoofing, rewritten as ONNX
 *   live40.onnx      person or picture, wider      Apache-2.0  the same
 */
import { createHash } from 'node:crypto'
import { existsSync, mkdirSync, readFileSync, renameSync, writeFileSync } from 'node:fs'
import { join as path } from 'node:path'
import { fileURLToPath } from 'node:url'
import { block, bytesOf, type Field, FLOAT, HALF, join, node, num, numberOf, port, read, tensor, textOf, toHalf, write } from './onnx.ts'
import { type Weights, weightsOf } from './weights.ts'

const spoof = 'https://raw.githubusercontent.com/minivision-ai/Silent-Face-Anti-Spoofing/master/resources/anti_spoof_models/'
type Model = { file: string; sha: string; from: string; name: string; fromSha: string; make: (b: Uint8Array) => Uint8Array }
const models: Model[] = [
  { file: 'live27.onnx', sha: '13737ba3fd926a97292f6ed7cb4e0dc7119559414f0f3a7fc8cbdc90c4cf4689', from: spoof, name: '2.7_80x80_MiniFASNetV2.pth', fromSha: 'a5eb02e1843f19b5386b953cc4c9f011c3f985d0ee2bb9819eea9a142099bec0', make: (b) => liveness(weightsOf(b), 'minifasnet_v2_2.7_80x80') },
  { file: 'live40.onnx', sha: '435840536599580f79913d7c3d432323fd798aa2ec131d6fab2d680be67a3b66', from: spoof, name: '4_0_0_80x80_MiniFASNetV1SE.pth', fromSha: '84ee1d37d96894d5e82de5a57df044ef80a58be2b218b5ed7cdfd875ec2f5990', make: (b) => liveness(weightsOf(b), 'minifasnet_v1se_4.0_80x80') },
  { file: 'sface.onnx', sha: '7afa7de5f90449cf678106881151a463fea82def6df98f0c8ade03fdeba9099b', from: 'https://huggingface.co/opencv/face_recognition_sface/resolve/3d7082438a6e4551e840c9b2bb60b71e8da4b524/', name: 'face_recognition_sface_2021dec.onnx', fromSha: '0ba9fbfa01b5270c96627c4ef784da859931e02f04419c829e83484087c34e79', make: smaller },
  // last, because the packaging script takes this file as the sign that all are there
  { file: 'yunet.onnx', sha: 'ebafce4e3c118d6554634be5c27ab333b4c047a9a8c3faf1d7cf93101c22f0f0', from: 'https://media.githubusercontent.com/media/opencv/opencv_zoo/main/models/face_detection_yunet/', name: 'face_detection_yunet_2026may.onnx', fromSha: 'ebafce4e3c118d6554634be5c27ab333b4c047a9a8c3faf1d7cf93101c22f0f0', make: (b) => b },
]

const sha = (b: Uint8Array) => createHash('sha256').update(b).digest('hex')
const folder = process.argv.indexOf('--from') > 0 ? process.argv[process.argv.indexOf('--from') + 1] : undefined
const target = fileURLToPath(new URL('../web/public/models/', import.meta.url))

async function get(m: Model): Promise<Uint8Array> {
  if (folder) return new Uint8Array(readFileSync(path(folder, m.name)))
  for (let attempt = 1; ; attempt++) {
    try {
      const r = await fetch(m.from + m.name)
      if (!r.ok) throw new Error(`the server answered ${r.status}`)
      return new Uint8Array(await r.arrayBuffer())
    } catch (e) {
      if (attempt === 3) throw new Error(`${m.name} could not be downloaded: ${(e as Error).message}`)
    }
  }
}

mkdirSync(target, { recursive: true })
for (const m of models) {
  const file = target + m.file
  if (existsSync(file) && sha(readFileSync(file)) === m.sha) {
    console.log(`${m.file} is here already`)
    continue
  }
  const got = await get(m)
  if (sha(got) !== m.fromSha) throw new Error(`${m.name} is not the file it should be. Nothing was changed.`)
  const made = m.make(got)
  if (sha(made) !== m.sha) throw new Error(`${m.file} came out differently than expected: ${sha(made)}`)
  writeFileSync(`${file}.part`, made)
  renameSync(`${file}.part`, file)
  console.log(`${m.file} ${(made.length / 1e6).toFixed(1)} MB`)
}

/** Stores the large weights in half precision and leaves out what only training needs. Halves the size; the results stay the same to four digits. */
function smaller(b: Uint8Array): Uint8Array {
  const model = read(b)
  const graph = read(bytesOf(model, 7)[0]!)
  const nodes = bytesOf(graph, 1).map(read)
  const weights = bytesOf(graph, 5).map(read)
  const known = new Set(weights.map((w) => textOf(w, 8)[0]!))
  const skipped = new Map(nodes.filter((n) => textOf(n, 4)[0] === 'Dropout').map((n) => [textOf(n, 2)[0]!, bytesOf(n, 1)[0]!]))

  const casts: Uint8Array[] = []
  const stored = weights.map((w) => {
    const dims = w.filter((f) => f.no === 1).map((f) => Number(f.value))
    const name = textOf(w, 8)[0]!
    if (numberOf(w, 2) !== FLOAT || dims.length < 2) return write(w)
    const raw = bytesOf(w, 9)[0] ?? bytesOf(w, 4)[0]!
    casts.push(node('Cast', [`${name}_h`], name, { to: FLOAT }))
    return tensor(`${name}_h`, dims, HALF, toHalf(new Float32Array(raw.slice().buffer)))
  })
  const kept = nodes.filter((n) => textOf(n, 4)[0] !== 'Dropout').map((n) => write(n.map((f): Field => (f.no === 1 ? { ...f, value: skipped.get(new TextDecoder().decode(f.value as Uint8Array)) ?? f.value } : f))))
  // weights that are also listed as inputs could be replaced by the caller, which stops the engine from preparing them once
  const inputs = bytesOf(graph, 11).filter((i) => !known.has(textOf(read(i), 1)[0]!))
  const lean = join([...[...casts, ...kept].map((n) => block(1, n)), block(2, bytesOf(graph, 2)[0]!), ...stored.map((w) => block(5, w)), ...inputs.map((i) => block(11, i)), ...bytesOf(graph, 12).map((o) => block(12, o))])
  return write(model.map((f) => (f.no === 7 ? { ...f, value: lean } : f)))
}

/** The published weights of MiniFASNet as an ONNX network. Each normalisation is folded into the layer before it. */
function liveness(w: Weights, title: string): Uint8Array {
  const nodes: Uint8Array[] = []
  const weights: Uint8Array[] = []
  const store = (name: string, dims: number[], values: Float32Array) => (weights.push(tensor(name, dims, FLOAT, new Uint8Array(values.buffer))), name)
  let made = 0
  const op = (kind: string, inputs: string[], attributes?: Record<string, number | number[]>, output = `t${++made}`) => (nodes.push(node(kind, inputs, output, attributes)), output)

  /** Multiplies each row by what the normalisation does to it. */
  const folded = (layer: string, norm: string) => {
    const { dims, data } = w[`${layer}.weight`]!
    const [scale, bias, mean, variance] = ['weight', 'bias', 'running_mean', 'running_var'].map((x) => w[`${norm}.${x}`]!.data)
    const k = Array.from(scale!, (s, i) => s / Math.sqrt(variance![i]! + 1e-5))
    const row = data.length / dims[0]!
    return { dims, values: data.map((v, i) => v * k[Math.floor(i / row)]!), shift: Float32Array.from(bias!, (b, i) => b - mean![i]! * k[i]!) }
  }
  const conv = (x: string, name: string, o: { layer?: string; norm?: string; stride?: number; pad?: number; apart?: boolean } = {}) => {
    const layer = `${name}.${o.layer ?? 'conv'}`
    const f = folded(layer, `${name}.${o.norm ?? 'bn'}`)
    return op('Conv', [x, store(`${layer}.w`, f.dims, f.values), store(`${layer}.b`, [f.shift.length], f.shift)], { kernel_shape: f.dims.slice(2), strides: Array(2).fill(o.stride ?? 1), pads: Array(4).fill(o.pad ?? 0), group: o.apart ? f.dims[0]! : 1 })
  }
  const step = (x: string, name: string, o?: Parameters<typeof conv>[2]) => {
    const y = conv(x, name, o)
    const a = w[`${name}.prelu.weight`]!.data
    return op('PRelu', [y, store(`${name}.a`, [a.length, 1, 1], a)])
  }
  const unit = (x: string, name: string, down: boolean) => {
    let y = step(x, `${name}.conv`)
    y = step(y, `${name}.conv_dw`, { stride: down ? 2 : 1, pad: 1, apart: true })
    y = conv(y, `${name}.project`)
    if (down) return y
    if (w[`${name}.se_module.fc1.weight`]) {
      let s = op('GlobalAveragePool', [y])
      s = op('Relu', [conv(s, `${name}.se_module`, { layer: 'fc1', norm: 'bn1' })])
      s = op('Sigmoid', [conv(s, `${name}.se_module`, { layer: 'fc2', norm: 'bn2' })])
      y = op('Mul', [y, s])
    }
    return op('Add', [x, y])
  }
  const units = (x: string, name: string, n: number) => Array.from({ length: n }).reduce<string>((y, _, i) => unit(y, `${name}.model.${i}`, false), x)

  let x = step('input', 'conv1', { stride: 2, pad: 1 })
  x = step(x, 'conv2_dw', { pad: 1, apart: true })
  x = units(unit(x, 'conv_23', true), 'conv_3', 4)
  x = units(unit(x, 'conv_34', true), 'conv_4', 6)
  x = units(unit(x, 'conv_45', true), 'conv_5', 2)
  x = conv(step(x, 'conv_6_sep'), 'conv_6_dw', { apart: true })
  x = op('Flatten', [x], { axis: 1 })
  const line = folded('linear', 'bn')
  x = op('Gemm', [x, store('linear.w', line.dims, line.values), store('linear.b', [line.shift.length], line.shift)], { transB: 1 })
  const last = w['prob.weight']!
  x = op('Gemm', [x, store('prob.w', last.dims, last.data)], { transB: 1 })
  op('Softmax', [x], { axis: 1 }, 'prob')

  const graph = [...nodes.map((n) => block(1, n)), block(2, title), ...weights.map((t) => block(5, t)), block(11, port('input', ['n', 3, 80, 80])), block(12, port('prob', ['n', 3]))]
  return join([num(1, 8), block(2, 'facemarq-minifasnet-port'), block(7, graph), block(8, [block(1, ''), num(2, 13)])])
}
