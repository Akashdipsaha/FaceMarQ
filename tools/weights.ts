/**
 * Reads the weights out of a PyTorch file of the older kind. Such a file is a list of Python instructions; only those that
 * describe tables of numbers are understood here, and nothing in the file is ever run.
 */
export type Weights = Record<string, { dims: number[]; data: Float32Array }>
type Part = { store: string; offset: number; dims: number[] }

export function weightsOf(file: Uint8Array): Weights {
  const view = new DataView(file.buffer, file.byteOffset, file.byteLength)
  const decode = (from: number, size: number) => new TextDecoder().decode(file.subarray(from, from + size))
  const mark = Symbol()
  const kinds: Record<string, string> = {}
  let at = 0

  const next = (): unknown => {
    const stack: any[] = []
    const memo: unknown[] = []
    const since = () => stack.splice(stack.lastIndexOf(mark)).slice(1)
    const fill = (items: any[]) => {
      const map = stack.at(-1) as Map<unknown, unknown>
      for (let i = 0; i < items.length; i += 2) map.set(items[i], items[i + 1])
    }
    for (;;) {
      const code = file[at++]!
      switch (code) {
        case 0x80: at++; break
        case 0x2e: return stack.pop()
        case 0x28: stack.push(mark); break
        case 0x29: stack.push([]); break
        case 0x5d: stack.push([]); break
        case 0x7d: stack.push(new Map()); break
        case 0x4e: stack.push(null); break
        case 0x88: stack.push(true); break
        case 0x89: stack.push(false); break
        case 0x4b: stack.push(file[at++]); break
        case 0x4d: stack.push(view.getUint16(at, true)); at += 2; break
        case 0x4a: stack.push(view.getInt32(at, true)); at += 4; break
        case 0x8a: { const n = file[at++]!; stack.push(file.subarray(at, at + n)); at += n; break }
        case 0x58: { const n = view.getUint32(at, true); stack.push(decode(at + 4, n)); at += 4 + n; break }
        case 0x71: memo[file[at++]!] = stack.at(-1); break
        case 0x72: memo[view.getUint32(at, true)] = stack.at(-1); at += 4; break
        case 0x68: stack.push(memo[file[at++]!]); break
        case 0x6a: stack.push(memo[view.getUint32(at, true)]); at += 4; break
        case 0x74: stack.push(since()); break
        case 0x85: stack.push([stack.pop()]); break
        case 0x86: { const b = stack.pop(); stack.push([stack.pop(), b]); break }
        case 0x65: { const items = since(); (stack.at(-1) as unknown[]).push(...items); break }
        case 0x73: { const v = stack.pop(); fill([stack.pop(), v]); break }
        case 0x75: { const items = since(); fill(items); break }
        // attributes of the outer dictionary, which hold no weights
        case 0x62: stack.pop(); break
        case 0x63: {
          const end = file.indexOf(10, file.indexOf(10, at) + 1)
          const name = decode(at, end - at).replace('\n', '.')
          if (!['collections.OrderedDict', 'torch._utils._rebuild_tensor_v2', 'torch.FloatStorage', 'torch.LongStorage'].includes(name)) throw new Error(`Unexpected ${name} in the weights`)
          stack.push(name)
          at = end + 1
          break
        }
        // a store of numbers: ('storage', kind, key, place, size)
        case 0x51: { const [, kind, key] = stack.pop(); kinds[key] = kind; stack.push(key); break }
        case 0x52: {
          const [args, what] = [stack.pop(), stack.pop()]
          stack.push(what === 'collections.OrderedDict' ? new Map() : ({ store: args[0], offset: args[1], dims: args[2] } satisfies Part))
          break
        }
        default: throw new Error(`Unexpected instruction ${code} in the weights`)
      }
    }
  }

  // magic number, version and facts about the computer come first
  next(); next(); next()
  const parts = next() as Map<string, Part>
  const raw = new Map<string, Uint8Array>()
  for (const key of next() as string[]) {
    const size = Number(view.getBigInt64(at, true)) * (kinds[key] === 'torch.FloatStorage' ? 4 : 8)
    raw.set(key, file.slice(at + 8, at + 8 + size))
    at += 8 + size
  }
  const out: Weights = {}
  for (const [name, p] of parts) {
    // counters of the training
    if (kinds[p.store] !== 'torch.FloatStorage') continue
    out[name.replace(/^module\./, '')] = { dims: p.dims, data: new Float32Array(raw.get(p.store)!.buffer).slice(p.offset, p.offset + p.dims.reduce((a, b) => a * b, 1)) }
  }
  return out
}
