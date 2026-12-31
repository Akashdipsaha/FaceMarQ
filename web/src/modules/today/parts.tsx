import { useFocusKey } from '@/app/focus-store'
import { useInfiniteQuery } from '@tanstack/react-query'
import { useEffect, useMemo, useRef, useState } from 'react'
import { useSearchParams } from 'react-router'
import type { Group, IssueKind } from '@/api/today'
import { type ApiError, call, queries, url } from '@/app/api'
import { useListChoices } from '@/app/focus'
import { nowMinutes, showDay, today } from '@/lib/dates'
import { Combobox, type IconName, type Tone, count } from '@/ui'
import './today.css'

/** Everybody belongs to exactly one of these. */
export const GROUPS: { group: Group; key: 'present' | 'due' | 'absent' | 'away' | 'holiday' | 'rest' | 'noData' | 'untracked'; label: string; tone: Tone; help: string }[] = [
  { group: 'Present', key: 'present', label: 'Present', tone: 'ok', help: 'Punched at least once, also on a day off or a holiday.' },
  { group: 'Due', key: 'due', label: 'Not due yet', tone: 'brand', help: 'The shift has not begun, or flexible hours are still running.' },
  { group: 'Absent', key: 'absent', label: 'Absent', tone: 'absent', help: 'The shift has begun and there is no punch, no leave and no day off.' },
  { group: 'Away', key: 'away', label: 'On leave or duty', tone: 'leave', help: 'Approved leave, or approved duty elsewhere.' },
  { group: 'Holiday', key: 'holiday', label: 'Holiday', tone: 'holiday', help: 'A holiday in the calendar of the person or unit.' },
  { group: 'Rest', key: 'rest', label: 'Weekly off', tone: 'away', help: 'A day off by the weekly pattern or the roster.' },
  { group: 'NoData', key: 'noData', label: 'No data', tone: 'miss', help: 'The terminal these people use was offline when their shift began. They may well be here.' },
  { group: 'Untracked', key: 'untracked', label: 'Not tracked', tone: 'half', help: 'No working rule yet, or no punch for 30 days.' },
]

export const REFUSED: Record<IssueKind, string> = {
  UnknownNumber: 'Unknown number',
  NotRecognised: 'Face not recognised',
  Blocked: 'Blocked, not let in',
  Left: 'No longer works here',
  OutsideArea: 'Phone outside the area',
  WrongClock: 'Terminal clock is wrong',
  MonthClosed: 'Month is closed',
}
export const refusedIcon = (k: IssueKind): IconName => (k === 'Blocked' || k === 'Left' ? 'prohibit' : k === 'OutsideArea' ? 'map-pin' : k === 'WrongClock' ? 'clock-countdown' : k === 'MonthClosed' ? 'lock' : 'question')

export const time = (at: string | null | undefined) => at?.slice(11, 16) ?? '–'
export const people = (n: number) => (n === 1 ? '1 person' : `${count(n)} people`)
export const percent = (n: number | null | undefined) => (n == null ? '–' : `${n} %`)
export const brief = (m: number) => (m < 60 ? `${m} min` : `${Math.floor(m / 60)} h${m % 60 ? ` ${m % 60} min` : ''}`)
/** "today 08:15", "yesterday 17:40" or "26 Dec, 09:00". */
export const when = (at: string) => {
  const day = at.slice(0, 10)
  const now = today()
  return day === now ? `today ${time(at)}` : `${showDay(day, day.slice(0, 4) === now.slice(0, 4) ? 'short' : 'normal')}, ${time(at)}`
}

/** The minute of the day at the company, moving on by itself. */
export function useNow() {
  const [now, set] = useState(() => nowMinutes())
  useEffect(() => {
    const t = setInterval(() => set(nowMinutes()), 10_000)
    return () => clearInterval(t)
  }, [])
  return now
}

export function useAddress() {
  const [params, setParams] = useSearchParams()
  const set = (changes: Record<string, string | number | readonly number[] | null>) =>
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
  return { get: (key: string) => params.get(key), units: params.getAll('unit').map(Number).filter((n) => n > 0), set }
}

export function UnitFilter() {
  const a = useAddress()
  const lists = useListChoices()
  const options = useMemo(() => {
    const units = lists?.units ?? []
    const ids = new Set(units.map((u) => u.id))
    const out: { value: number; label: string; depth: number }[] = []
    const walk = (parent: number | null, depth: number) => {
      for (const u of units) if (parent == null ? u.parentId == null || !ids.has(u.parentId) : u.parentId === parent) out.push({ value: u.id, label: u.name, depth }), walk(u.id, depth + 1)
    }
    walk(null, 0)
    return out
  }, [lists])
  // its place is kept while the list loads
  if (lists && options.length < 2) return null
  return (
    <div className="td-unit">
      <Combobox multiple size="sm" aria-label="Units" allLabel="All units" noun="units" options={options} value={a.units} onChange={(v) => a.set({ unit: v })} />
    </div>
  )
}

/** Runs at most once in the given time, and once more at the end when it was called in between. */
export function useThrottled(run: () => void, ms: number) {
  const latest = useRef(run)
  latest.current = run
  const state = useRef<{ last: number; timer?: ReturnType<typeof setTimeout> }>({ last: 0 })
  useEffect(() => () => clearTimeout(state.current.timer), [])
  return () => {
    const s = state.current
    if (s.timer) return
    s.timer = setTimeout(
      () => {
        s.timer = undefined
        s.last = Date.now()
        latest.current()
      },
      Math.max(0, ms - (Date.now() - s.last)),
    )
  }
}

/** Loads only some blocks of the page again. */
export const reload = (...blocks: string[]) => void queries.invalidateQueries({ predicate: (q) => q.queryKey[0] === 'today' && blocks.some((b) => String(q.queryKey[1] ?? '').split('?')[0] === `/api/today/${b}`) })

export function usePages<R>(path: string | null, params: Parameters<typeof url>[1], size = 100) {
  const address = path == null ? '' : url(path, { ...params, take: size })
  const focus = useFocusKey('today')
  const q = useInfiniteQuery<{ rows: R[]; total: number }, ApiError>({
    queryKey: ['today', 'pages', address, focus],
    queryFn: ({ pageParam }) => call('GET', `${address}&skip=${pageParam as number}`),
    initialPageParam: 0,
    getNextPageParam: (last, all) => {
      const have = all.reduce((n, p) => n + p.rows.length, 0)
      return last.rows.length && have < last.total ? have : undefined
    },
    enabled: path != null,
  })
  const rows = useMemo(() => q.data?.pages.flatMap((p) => p.rows), [q.data])
  return { rows, total: q.data?.pages[0]?.total, error: q.error, loading: q.isLoading, more: () => q.hasNextPage && !q.isFetchingNextPage && void q.fetchNextPage() }
}
