import { useEffect, useRef } from 'react'

type Handler = (data: any) => void
const handlers = new Map<string, Set<Handler>>()
let source: EventSource | null = null

/** Nothing to do before a page wants to know something. */
export const openLive = () => void (handlers.size && open())
function open() {
  if (source) return
  source = new EventSource('/api/live')
  for (const topic of ['punch', 'terminal', 'alert', 'job', 'task']) source.addEventListener(topic, (e) => handlers.get(topic)?.forEach((h) => h(JSON.parse((e as MessageEvent).data))))
}
export function closeLive() {
  source?.close()
  source = null
}

/** Runs when the server reports something: punch, terminal, alert, job or task. */
export function useLive(topic: 'punch' | 'terminal' | 'alert' | 'job' | 'task', handler: Handler) {
  const latest = useRef(handler)
  latest.current = handler
  useEffect(() => {
    open()
    const h: Handler = (d) => latest.current(d)
    const set = handlers.get(topic) ?? handlers.set(topic, new Set()).get(topic)!
    set.add(h)
    return () => void set.delete(h)
  }, [topic])
}
