import wasmUrl from 'onnxruntime-web/ort-wasm-simd-threaded.wasm?url'
import workerUrl from './face.worker.ts?worker&url'
import type { Answer, Ask, Net, Studied, Watched } from './talk.ts'
import type { Rules } from './watch.ts'

/** The first characters of each file's checksum: a new network gets a new address, so an old copy is never used. */
const files: Record<Net, string> = { yunet: 'ebafce4e', sface: '7afa7de5', live27: '13737ba3', live40: '43584053' }

async function bytes(address: string) {
  const r = await fetch(address)
  const b = r.ok ? await r.arrayBuffer() : null
  // a server without the files may answer with the start page instead
  if (!b || new Uint8Array(b)[0] === 60) throw new Error('models')
  return b
}

/**
 * A worker looks for a service worker by its own address and would find none, so without a network it could load nothing.
 * Therefore the page, which the kiosk's service worker does look after, fetches everything, the worker's code included.
 */
async function start() {
  if (import.meta.env.DEV) return new Worker(workerUrl, { type: 'module' })
  const r = await fetch(workerUrl)
  if (!r.ok) throw new Error('worker')
  const address = URL.createObjectURL(new Blob([await r.text()], { type: 'text/javascript' }))
  const w = new Worker(address)
  setTimeout(() => URL.revokeObjectURL(address), 30_000)
  return w
}

/** Face recognition in a worker of its own, so the page stays smooth while it computes. */
export class Engine {
  private worker: Worker | null = null
  private closed = false
  private open = new Map<number, { ok: (v: never) => void; no: (e: Error) => void }>()
  private n = 0

  private listen(w: Worker) {
    this.worker = w
    w.onmessage = ({ data }: MessageEvent<Answer>) => {
      const w = this.open.get(data.id)
      this.open.delete(data.id)
      if (data.error === undefined) w?.ok(data.value as never)
      else w?.no(new Error(data.error))
    }
    w.onerror = () => this.fail('The recognition could not be started.')
  }

  private fail(why: string) {
    for (const w of this.open.values()) w.no(new Error(why))
    this.open.clear()
  }
  private ask<T>(ask: Ask, give: Transferable[] = []) {
    return new Promise<T>((ok, no) => {
      if (!this.worker) return no(new Error('closed'))
      this.open.set(++this.n, { ok, no })
      this.worker.postMessage({ id: this.n, ask }, give)
    })
  }

  async load(live: boolean) {
    const names: Net[] = live ? ['yunet', 'sface', 'live27', 'live40'] : ['yunet', 'sface']
    const [worker, wasm, ...nets] = await Promise.all([this.worker ?? start(), bytes(wasmUrl), ...names.map((n) => bytes(`/models/${n}.onnx?v=${files[n]}`))])
    if (this.closed) return worker.terminate()
    if (!this.worker) this.listen(worker)
    await this.ask<void>({ do: 'load', wasm, nets: Object.fromEntries(names.map((n, i) => [n, nets[i]])) }, [wasm, ...nets])
  }
  rules = (rules: Rules) => this.ask<void>({ do: 'rules', rules })
  people = (owners: number[], vectors: Float32Array) => this.ask<void>({ do: 'people', owners, vectors })
  reset = () => this.ask<void>({ do: 'reset' })
  watch = (image: ImageBitmap, t: number, idle: boolean) => this.ask<Watched>({ do: 'watch', image, t, idle }, [image])
  study = (image: ImageBitmap) => this.ask<Studied>({ do: 'study', image }, [image])
  portrait = (image: ImageBitmap) => this.ask<Blob>({ do: 'portrait', image }, [image])

  close() {
    this.closed = true
    this.worker?.terminate()
    this.worker = null
    this.fail('closed')
  }
}

/** Why recognition is not available, in words for the page. */
export const engineTrouble = (e: unknown) =>
  e instanceof Error && e.message === 'models'
    ? 'The files for face recognition are missing on the server. Ask your administrator to run "node tools/get-models.ts".'
    : 'Face recognition cannot run in this browser. Update it, or use a current Chrome, Edge or Safari.'
