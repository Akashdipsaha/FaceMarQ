import { useInfiniteQuery } from '@tanstack/react-query'
import { type ReactNode, useEffect, useMemo, useRef, useState } from 'react'
import { useSearchParams } from 'react-router'
import type { PersonChoice } from '@/api/platform'
import { type ApiError, call, url, useApi, useChoices } from '@/app/api'
import { getZone } from '@/lib/dates'
import { Combobox, Icon, Search, count } from '@/ui'
import './setup.css'

export const people = (n: number) => (n === 1 ? '1 person' : `${count(n)} people`)
export const many = (n: number, one: string, more = `${one}s`) => `${count(n)} ${n === 1 ? one : more}`

const day = (at: string) => new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: getZone() }).format(new Date(at))
export const clock = (at: string) => new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit', hourCycle: 'h23', timeZone: getZone() }).format(new Date(at))
/** "Today, 09:12" or "26 Dec 2026, 09:12", at the company. */
export const moment = (at: string) => {
  const d = day(at)
  return `${d === day(new Date().toISOString()) ? 'Today' : d}, ${clock(at)}`
}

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

/** A search box that waits until somebody stops typing, and keeps its words in the address. */
export function SearchBox({ placeholder, width = 250 }: { placeholder: string; width?: number }) {
  const a = useAddress()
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
  return <Search size="sm" value={text} onChange={setText} placeholder={placeholder} width={width} />
}

/** Items in the order of their tree. */
export function tree<T extends { id: number; parentId: number | null }>(items: readonly T[]) {
  const ids = new Set(items.map((u) => u.id))
  const out: { item: T; depth: number }[] = []
  const walk = (parent: number | null, depth: number) => {
    for (const u of items) if (parent == null ? u.parentId == null || !ids.has(u.parentId) : u.parentId === parent) out.push({ item: u, depth }), walk(u.id, depth + 1)
  }
  walk(null, 0)
  return out
}

export function useUnits() {
  const lists = useChoices()
  return useMemo(() => tree(lists?.units ?? []).map(({ item, depth }) => ({ value: item.id, label: item.name, hint: item.code, depth })), [lists])
}

export function PersonField({ value, label, hint, error, name, onChange, size, placeholder = 'Name or number' }: { value: number | null; name?: string; label?: ReactNode; hint?: ReactNode; error?: string; onChange: (id: number | null, person?: PersonChoice) => void; size?: 'sm'; placeholder?: string }) {
  const [text, setText] = useState('')
  const { data, isFetching } = useApi<PersonChoice[]>('choices/people', { q: text })
  const known = useRef<{ value: number; label: string } | null>(value && name ? { value, label: name } : null)
  const options = (data ?? []).map((p) => ({ value: p.id, label: p.name, hint: `${p.empNo}, ${p.unit}` }))
  if (value && known.current?.value === value && !options.some((o) => o.value === value)) options.unshift({ ...known.current, hint: '' })
  return (
    <Combobox
      label={label}
      hint={hint}
      error={error}
      size={size}
      aria-label={typeof label === 'string' ? label : 'Person'}
      clearable
      placeholder={placeholder}
      options={options}
      value={value}
      loading={isFetching}
      onSearch={setText}
      onChange={(id) => {
        const p = data?.find((x) => x.id === id)
        if (p) known.current = { value: p.id, label: p.name }
        onChange(id, p)
      }}
    />
  )
}

/** Reads a long list part by part. */
export function usePages<P extends { rows: unknown[]; total: number }>(path: string, params: Parameters<typeof url>[1], size = 60, every?: number) {
  const address = url(path, { ...params, take: size })
  const q = useInfiniteQuery<P, ApiError>({
    queryKey: ['setup', 'pages', address],
    queryFn: ({ pageParam }) => call<P>('GET', `${address}&skip=${pageParam as number}`),
    initialPageParam: 0,
    getNextPageParam: (last, all) => {
      const have = all.reduce((n, p) => n + p.rows.length, 0)
      return last.rows.length && have < last.total ? have : undefined
    },
    placeholderData: (before) => before,
    refetchInterval: every,
  })
  const rows = useMemo(() => q.data?.pages.flatMap((p) => p.rows) as P['rows'] | undefined, [q.data])
  return { rows, first: q.data?.pages[0], total: q.data?.pages[0]?.total, error: q.error, loading: q.isLoading, stale: q.isPlaceholderData, more: () => q.hasNextPage && !q.isFetchingNextPage && void q.fetchNextPage() }
}

export const Hint = ({ children }: { children: ReactNode }) => (
  <p className="st-hint">
    <Icon name="info" size={17} />
    <span>{children}</span>
  </p>
)

/** Text into a file, for lists that exist only on this page, such as new passwords. */
export function saveText(name: string, text: string) {
  const a = document.createElement('a')
  a.href = URL.createObjectURL(new Blob(['\ufeff' + text], { type: 'text/csv;charset=utf-8' }))
  a.download = name
  a.click()
  setTimeout(() => URL.revokeObjectURL(a.href), 2000)
}
