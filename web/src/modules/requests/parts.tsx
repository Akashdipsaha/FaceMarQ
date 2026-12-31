import { useFocusKey } from '@/app/focus-store'
import { useInfiniteQuery } from '@tanstack/react-query'
import { type CSSProperties, type ReactNode, useEffect, useMemo, useRef, useState } from 'react'
import { useSearchParams } from 'react-router'
import type { PersonChoice } from '@/api/platform'
import type { RequestStepRow } from '@/api/requests'
import { type ApiError, call, url, useApi } from '@/app/api'
import { useListChoices } from '@/app/focus'
import { type Choice, Combobox, Icon, Search, Skeleton, TextArea, type Tone, Button, told } from '@/ui'
import './requests.css'
import { STEPS, unitTree, when } from './words'

export const gap = (px: number) => ({ '--gap': `${px}px` }) as CSSProperties

/** Choices kept in the address, so a page can be bookmarked and sent to someone. */
export function useAddress() {
  const [params, setParams] = useSearchParams()
  const set = (changes: Record<string, string | number | readonly (string | number)[] | null>) =>
    setParams(
      (before) => {
        const next = new URLSearchParams(before)
        for (const [k, v] of Object.entries(changes)) {
          next.delete(k)
          if (Array.isArray(v)) for (const x of v) next.append(k, String(x))
          else if (v != null && v !== '') next.set(k, String(v))
        }
        return next
      },
      { replace: true },
    )
  return { get: (key: string) => params.get(key), ids: (key: string) => params.getAll(key).map(Number).filter((n) => n > 0), set }
}

/** Name, unit and department above a list. */
export function Filters({ children }: { children?: ReactNode }) {
  const a = useAddress()
  const lists = useListChoices()
  const units = useMemo(() => unitTree(lists?.units), [lists])
  const [text, setText] = useState(a.get('q') ?? '')
  const sent = useRef(text)
  useEffect(() => {
    if (text === sent.current) return
    const t = setTimeout(() => {
      sent.current = text
      a.set({ q: text.trim() })
    }, 250)
    return () => clearTimeout(t)
  }, [text])
  const any = a.ids('unit').length || a.ids('department').length || a.get('q')
  return (
    <div className="filters">
      <Search size="sm" value={text} onChange={setText} placeholder="Name or number" width={190} />
      {(!lists || units.length > 1) && (
        <div className="rq-filter">
          <Combobox multiple size="sm" aria-label="All units" allLabel="All units" noun="units" options={units} value={a.ids('unit')} onChange={(unit) => a.set({ unit })} />
        </div>
      )}
      {(!lists || lists.departments.length > 0) && (
        <div className="rq-filter">
          <Combobox multiple size="sm" aria-label="All departments" allLabel="All departments" noun="departments" options={(lists?.departments ?? []).map((d) => ({ value: d.id, label: d.name }))} value={a.ids('department')} onChange={(department) => a.set({ department })} />
        </div>
      )}
      {children}
      {any ? (
        <Button
          size="sm"
          kind="quiet"
          onClick={() => {
            sent.current = ''
            setText('')
            a.set({ q: null, unit: null, department: null })
          }}
        >
          Clear filters
        </Button>
      ) : null}
    </div>
  )
}
export function useFilters() {
  const a = useAddress()
  return { q: a.get('q') ?? undefined, unit: a.ids('unit'), department: a.ids('department') }
}

/** Reads a long list part by part. Call `more` when its end comes into view. */
export function usePages<P extends { rows: unknown[]; total: number }>(path: string, params: Parameters<typeof url>[1], size = 50) {
  const address = url(path, { ...params, take: size })
  const focus = useFocusKey(path.split('/')[0])
  const q = useInfiniteQuery<P, ApiError>({
    queryKey: [path.split('/')[0], 'pages', address, focus],
    queryFn: ({ pageParam }) => call<P>('GET', `${address}&skip=${pageParam as number}`),
    initialPageParam: 0,
    getNextPageParam: (last, all) => {
      const have = all.reduce((n, p) => n + p.rows.length, 0)
      return last.rows.length && have < last.total ? have : undefined
    },
    placeholderData: (before) => before,
  })
  const rows = useMemo(() => q.data?.pages.flatMap((p) => p.rows) as P['rows'] | undefined, [q.data])
  return { rows, first: q.data?.pages[0], total: q.data?.pages[0]?.total, error: q.error, loading: q.isLoading, stale: q.isPlaceholderData, complete: !!q.data && !q.hasNextPage, more: () => q.hasNextPage && !q.isFetchingNextPage && void q.fetchNextPage(), again: () => void q.refetch() }
}

/** Asks the server what a change would do, a moment after the last keystroke. */
export function usePreview<T>(path: string, body: unknown | null) {
  const key = body == null ? '' : JSON.stringify(body)
  const [state, set] = useState<{ key: string; data?: T; error?: ApiError }>({ key: '' })
  useEffect(() => {
    if (!key) return
    let live = true
    const t = setTimeout(() => {
      call<T>('POST', path, JSON.parse(key)).then(
        (data) => live && set({ key, data }),
        (error: ApiError) => live && set({ key, error }),
      )
    }, 250)
    return () => {
      live = false
      clearTimeout(t)
    }
  }, [key, path])
  // what was known before stays until the new answer is there, so nothing blinks
  return { data: key ? state.data : undefined, error: key ? state.error : undefined, busy: !!key && state.key !== key }
}

/** Finds one person or several by name or number. */
export function PeoplePicker({ label, value, onChange, error, multiple, known = [] }: { label: string; value: number[]; onChange: (v: number[]) => void; error?: string; multiple?: boolean; known?: { id: number; name: string }[] }) {
  const [q, setQ] = useState('')
  const [text, setText] = useState('')
  useEffect(() => {
    const t = setTimeout(() => setText(q), 200)
    return () => clearTimeout(t)
  }, [q])
  const { data, isFetching } = useApi<PersonChoice[]>('choices/people', { q: text })
  const seen = useRef(new Map<number, Choice<number>>(known.map((p) => [p.id, { value: p.id, label: p.name }])))
  for (const p of data ?? []) seen.current.set(p.id, { value: p.id, label: p.name, hint: `${p.empNo} · ${p.unit}` })
  const found = (data ?? []).map((p) => seen.current.get(p.id)!)
  const options = [...value.filter((id) => !found.some((f) => f.value === id)).flatMap((id) => seen.current.get(id) ?? []), ...found]
  const shared = { label, options, onSearch: setQ, loading: isFetching, error, placeholder: 'Type a name or number', icon: 'user' as const, emptyText: 'Nobody found' }
  return multiple ? <Combobox multiple {...shared} noun="people" value={value} onChange={onChange} /> : <Combobox {...shared} value={value[0] ?? null} onChange={(v) => onChange(v == null ? [] : [v])} />
}

/** What happened, the newest at the end. */
export function History({ steps }: { steps: RequestStepRow[] }) {
  return (
    <ol className="rq-steps">
      {steps.map((s, i) => {
        const w = STEPS[s.action] ?? { text: s.action, tone: 'away' as Tone, icon: 'circle' as const }
        return (
          <li key={i} data-tone={w.tone}>
            <span className="rq-steps-mark">
              <Icon name={w.icon} size={16} fill />
            </span>
            <div>
              <div className="row between wrap" style={{ gap: '0 12px' }}>
                <b>{w.text}</b>
                <span className="faint sm num">{when(s.at)}</span>
              </div>
              {s.by && <div className="muted sm">{s.by}</div>}
              {s.note && <p className="rq-quote">{s.note}</p>}
            </div>
          </li>
        )
      })}
    </ol>
  )
}

/** A text with quick answers under it. */
export function Words({ label, value, onChange, options, error, placeholder, autoFocus }: { label: string; value: string; onChange: (v: string) => void; options: readonly string[]; error?: string; placeholder?: string; autoFocus?: boolean }) {
  return (
    <div className="stack" style={gap(8)}>
      <TextArea className="rq-words" label={label} value={value} onChange={onChange} error={error} placeholder={placeholder} maxLength={1000} rows={2} data-autofocus={autoFocus || undefined} />
      <div className="row wrap" style={{ gap: 6 }}>
        {options.map((o) => (
          <button key={o} type="button" className="rq-chip" aria-pressed={value === o} onClick={(e) => (onChange(o), told(e.currentTarget))}>
            {o}
          </button>
        ))}
      </div>
    </div>
  )
}

export function Loading({ rows = 4, h = 52 }: { rows?: number; h?: number }) {
  return (
    <div className="stack" style={gap(10)} aria-busy>
      {Array.from({ length: rows }, (_, i) => (
        <Skeleton key={i} h={h} r={10} />
      ))}
    </div>
  )
}

/** Forms are longer than a phone is high: after a refusal the first message is brought into sight. */
export function useShowError(error: unknown) {
  const box = useRef<HTMLDivElement>(null)
  useEffect(() => {
    if (!error) return
    const message = box.current?.querySelector('.err')
    if (!message) return
    message.scrollIntoView({ block: 'center', behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth' })
    message.closest('.field')?.querySelector<HTMLElement>('input, textarea')?.focus({ preventScroll: true })
  }, [error])
  return box
}
