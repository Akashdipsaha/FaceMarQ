import { QueryClient, useMutation, type UseMutationOptions, useQuery } from '@tanstack/react-query'
import type { Choices } from '@/api/platform'
import { useEffect } from 'react'
import { toast } from '@/ui'
import { useFocusKey } from './focus-store'
import { heard } from './version'

/** An answer from the server that says what is wrong. `field` names the input it belongs to. */
export class ApiError extends Error {
  readonly status: number
  readonly field: string | null
  constructor(message: string, status: number, field: string | null = null) {
    super(message)
    this.status = status
    this.field = field
  }
}

type Params = Record<string, string | number | boolean | null | undefined | readonly (string | number)[]>
/** Adds what is set to an address: url('people', { q, unit }). Lists are repeated. */
export function url(path: string, params: Params = {}): string {
  const q = new URLSearchParams()
  for (const [k, v] of Object.entries(params)) {
    if (Array.isArray(v)) for (const x of v) q.append(k, String(x))
    else if (v != null && v !== '' && v !== false) q.set(k, String(v))
  }
  const s = q.toString()
  return `/api/${path}${s ? `?${s}` : ''}`
}

export async function call<T = void>(method: string, address: string, body?: unknown): Promise<T> {
  let r: Response
  try {
    r = await fetch(address.startsWith('/api') ? address : `/api/${address}`, {
      method,
      headers: body === undefined || body instanceof FormData ? undefined : { 'Content-Type': 'application/json' },
      body: body === undefined ? undefined : body instanceof FormData ? body : JSON.stringify(body),
    })
  } catch {
    throw new ApiError('The server cannot be reached. Check the network and try again.', 0)
  }
  heard(r.headers.get('X-Version'))
  if (!r.ok) {
    const p = (await r.json().catch(() => null)) as { message?: string; field?: string } | null
    // the session ran out: the app asks for a new sign-in
    if (r.status === 401 && !address.includes('auth/')) queries.invalidateQueries({ queryKey: ['auth/state'] })
    throw new ApiError(p?.message ?? 'The server did not answer as expected. Please try again.', r.status, p?.field ?? null)
  }
  return r.status === 204 || r.headers.get('Content-Length') === '0' ? (undefined as T) : ((await r.json()) as T)
}

export const queries = new QueryClient({
  defaultOptions: {
    queries: { staleTime: 20_000, retry: (n, e) => n < 2 && !(e instanceof ApiError && e.status >= 400 && e.status < 500), refetchOnWindowFocus: true },
  },
})

/** Reads from the API. The first part of the path is the key: after a change, refresh('people') reloads all of them. */
export function useApi<T>(path: string | null, params: Params = {}, options: { every?: number; keep?: boolean } = {}) {
  const address = path == null ? '' : url(path, params)
  const area = path?.split('/')[0]
  const focus = useFocusKey(area)
  return useQuery<T, ApiError>({
    queryKey: [area === 'auth' ? path : area, address, focus],
    queryFn: () => call<T>('GET', address),
    enabled: path != null,
    refetchInterval: options.every,
    placeholderData: options.keep === false ? undefined : (before) => before,
  })
}

/** Loads the given areas again, such as refresh('people', 'choices'). Without names: everything. */
export const refresh = (...areas: string[]) => Promise.all(areas.length ? areas.map((a) => queries.invalidateQueries({ queryKey: [a] })) : [queries.invalidateQueries()])

/**
 * Sends a change. `areas` are reloaded afterwards. Errors that belong to a field are left to the form
 * (see `fieldError`), all others are shown as a message.
 */
export function useSend<In = void, Out = void>(send: (input: In) => Promise<Out>, o: { areas?: string[]; done?: string | ((out: Out, input: In) => string); after?: (out: Out, input: In) => void } & Omit<UseMutationOptions<Out, ApiError, In>, 'mutationFn' | 'onSuccess' | 'onError'> = {}) {
  const { areas, done, after, ...rest } = o
  const sent = useMutation<Out, ApiError, In>({
    ...rest,
    mutationFn: send,
    onSuccess: (out, input) => {
      if (areas) void refresh(...areas)
      if (done) toast.ok(typeof done === 'function' ? done(out, input) : done)
      after?.(out, input)
    },
    onError: (e) => {
      if (!e.field) toast.error(e.message)
    },
  })
  // the message under a field goes as soon as that field is changed
  const { reset } = sent
  const wrong = !!sent.error?.field
  useEffect(() => {
    if (!wrong) return
    const changed = (e: Event) => (e.target as Element).closest?.('.field')?.querySelector('[data-invalid]') && reset()
    document.addEventListener('input', changed, true)
    return () => document.removeEventListener('input', changed, true)
  }, [wrong, reset])
  return sent
}

/** The message for one input after a failed `useSend`. */
export const fieldError = (error: ApiError | null | undefined, field: string) => (error?.field === field ? error.message : undefined)

/** Units, departments, shifts and so on for filters and forms. */
export const useChoices = () => useApi<Choices>('choices').data

/** Address of a photo or document. */
export const file = (id: string | null | undefined) => (id ? `/api/files/${id}` : null)
