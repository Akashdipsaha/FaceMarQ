/** Just enough of the ONNX file format (Protocol Buffers) to rewrite and to build the small networks used here. */
const text = new TextEncoder()

export type Field = { no: number; wire: number; value: bigint | Uint8Array }

/** Splits a message into its fields, without copying their contents. */
export function read(b: Uint8Array): Field[] {
  const out: Field[] = []
  let at = 0
  const varint = () => {
    let n = 0n
    for (let shift = 0n; ; shift += 7n) {
      const x = b[at++]!
      n |= BigInt(x & 127) << shift
      if (x < 128) return n
    }
  }
  while (at < b.length) {
    const tag = Number(varint())
    const wire = tag & 7
    if (wire === 0) out.push({ no: tag >> 3, wire, value: varint() })
    else {
      const size = wire === 2 ? Number(varint()) : wire === 5 ? 4 : 8
      out.push({ no: tag >> 3, wire, value: b.subarray(at, (at += size)) })
    }
  }
  return out
}

export const bytesOf = (f: Field[], no: number) => f.filter((x) => x.no === no).map((x) => x.value as Uint8Array)
export const textOf = (f: Field[], no: number) => bytesOf(f, no).map((x) => new TextDecoder().decode(x))
export const numberOf = (f: Field[], no: number) => Number(f.find((x) => x.no === no)?.value ?? 0)

export function join(parts: Uint8Array[]): Uint8Array {
  const out = new Uint8Array(parts.reduce((n, p) => n + p.length, 0))
  let at = 0
  for (const p of parts) (out.set(p, at), (at += p.length))
  return out
}
function varint(n: bigint): Uint8Array {
  const out: number[] = []
  for (n = BigInt.asUintN(64, n); n > 127n; n >>= 7n) out.push(Number(n & 127n) | 128)
  return Uint8Array.from([...out, Number(n)])
}
export const num = (no: number, n: number | bigint) => join([varint(BigInt(no << 3)), varint(BigInt(n))])
export const block = (no: number, b: Uint8Array | string | Uint8Array[]) => {
  const body = typeof b === 'string' ? text.encode(b) : Array.isArray(b) ? join(b) : b
  return join([varint(BigInt((no << 3) | 2)), varint(BigInt(body.length)), body])
}
export const write = (fields: Field[]) => join(fields.map((f) => (typeof f.value === 'bigint' ? num(f.no, f.value) : f.wire === 2 ? block(f.no, f.value) : join([varint(BigInt((f.no << 3) | f.wire)), f.value]))))

export const FLOAT = 1
export const HALF = 10
export const tensor = (name: string, dims: number[], type: number, raw: Uint8Array) => join([...dims.map((d) => num(1, d)), num(2, type), block(8, name), block(9, raw)])

/** One operation. Numbers and lists of numbers are the only kinds of attribute needed. */
export function node(op: string, inputs: string[], output: string, attributes: Record<string, number | number[]> = {}) {
  const extra = Object.keys(attributes).sort().map((k) => {
    const v = attributes[k]!
    return block(5, Array.isArray(v) ? [block(1, k), ...v.map((x) => num(8, x)), num(20, 7)] : [block(1, k), num(3, v), num(20, 2)])
  })
  return join([...inputs.map((i) => block(1, i)), block(2, output), block(4, op), ...extra])
}
/** Name and shape of an input or output. A word stands for a size that may vary. */
export const port = (name: string, shape: (number | string)[]) => join([block(1, name), block(2, [block(1, [num(1, FLOAT), block(2, shape.map((d) => block(1, typeof d === 'number' ? num(1, d) : block(2, d))))])])])

/** Half precision: rounds to the nearest value, ties to even, as the standard says. */
export function toHalf(v: Float32Array): Uint8Array {
  const bits = new Uint32Array(v.buffer, v.byteOffset, v.length)
  const out = new Uint16Array(v.length)
  for (let i = 0; i < v.length; i++) {
    const x = bits[i]!
    const sign = (x >>> 16) & 0x8000
    const e = ((x >>> 23) & 255) - 112
    let m = x & 0x7fffff
    if (e >= 31) out[i] = sign | 0x7c00
    else {
      let shift = 13
      if (e <= 0) {
        if (e < -10) {
          out[i] = sign
          continue
        }
        m |= 0x800000
        shift = 14 - e
      }
      const rest = m & ((1 << shift) - 1)
      const half = 1 << (shift - 1)
      const kept = (m >>> shift) + (rest > half || (rest === half && (m >>> shift) & 1) ? 1 : 0)
      out[i] = sign | ((e > 0 ? e << 10 : 0) + kept)
    }
  }
  return new Uint8Array(out.buffer)
}
