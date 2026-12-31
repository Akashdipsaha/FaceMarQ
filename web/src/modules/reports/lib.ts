import { useCallback, useMemo, useState } from 'react'
import { useSearchParams } from 'react-router'
import type { ReportCell, ReportGallery, ReportInfo } from '@/api/reports'
import { ApiError, useApi } from '@/app/api'
import { useListChoices } from '@/app/focus'
import { type Day, addDays, addMonths, daysBetween, firstOf, lastOf, monthOf, today, weekStart } from '@/lib/dates'
import { type Choice, type Tone, count, hhmm, toast } from '@/ui'
import './reports.css'

export const useGallery = () => useApi<ReportGallery>('reports')

/* ------------------------------------------------------------------ periods */

export type Period = { from: Day; to: Day }
/** The same periods the server knows. They move with the calendar, so a saved view stays right. */
export const PERIODS: { key: string; label: string; of: (t: Day) => Period }[] = [
  { key: 'today', label: 'Today', of: (t) => ({ from: t, to: t }) },
  { key: 'yesterday', label: 'Yesterday', of: (t) => ({ from: addDays(t, -1), to: addDays(t, -1) }) },
  { key: 'thisWeek', label: 'This week', of: (t) => ({ from: weekStart(t), to: t }) },
  { key: 'lastWeek', label: 'Last week', of: (t) => ({ from: addDays(weekStart(t), -7), to: addDays(weekStart(t), -1) }) },
  { key: 'last7', label: 'Last 7 days', of: (t) => ({ from: addDays(t, -6), to: t }) },
  { key: 'thisMonth', label: 'This month', of: (t) => ({ from: firstOf(monthOf(t)), to: t }) },
  { key: 'lastMonth', label: 'Last month', of: (t) => ({ from: firstOf(addMonths(monthOf(t), -1)), to: lastOf(addMonths(monthOf(t), -1)) }) },
  { key: 'last30', label: 'Last 30 days', of: (t) => ({ from: addDays(t, -29), to: t }) },
]
export const periodLabel = (key: string | null | undefined) => PERIODS.find((p) => p.key === key)?.label
export function periodOf(q: URLSearchParams, usual: string | null): Period {
  const from = q.get('from')
  if (from) return { from, to: q.get('to') ?? from }
  return (PERIODS.find((p) => p.key === q.get('period')) ?? PERIODS.find((p) => p.key === usual) ?? PERIODS[0]!).of(today())
}
/** Dates that have a name are kept by name. On the first of a month several fit; then the usual one of the report wins. */
export function nameOf(r: Period, usual: string | null): string | null {
  const fits = PERIODS.filter((p) => {
    const x = p.of(today())
    return x.from === r.from && x.to === r.to
  })
  return (fits.find((p) => p.key === usual) ?? fits[0])?.key ?? null
}

/* ------------------------------------------------------------- the address */

export type Changes = Record<string, string | number | readonly (string | number)[] | null>
export const change = (before: URLSearchParams, changes: Changes) => {
  const next = new URLSearchParams(before)
  for (const [k, v] of Object.entries(changes)) {
    next.delete(k)
    if (Array.isArray(v)) for (const x of v) next.append(k, String(x))
    else if (v != null && v !== '') next.set(k, String(v))
  }
  return next
}
export function useAddress() {
  const [params, setParams] = useSearchParams()
  const set = useCallback((changes: Changes) => setParams((before) => change(before, changes), { replace: true }), [setParams])
  const ids = (key: string) => params.getAll(key).map(Number).filter((n) => n > 0)
  return { params, set, setParams, get: (k: string) => params.get(k), all: (k: string) => params.getAll(k), ids }
}

/** Units in the order of the tree, indented. */
export function useUnits(): Choice<number>[] {
  const units = useListChoices()?.units
  return useMemo(() => {
    if (!units) return []
    const ids = new Set(units.map((u) => u.id))
    const out: Choice<number>[] = []
    const walk = (parent: number | null, depth: number) => {
      for (const u of units) if (parent == null ? u.parentId == null || !ids.has(u.parentId) : u.parentId === parent) out.push({ value: u.id, label: u.name, depth }), walk(u.id, depth + 1)
    }
    walk(null, 0)
    return out
  }, [units])
}

/* ------------------------------------------------------------------ values */

export const hours = (m: number) => `${m < 0 ? '-' : ''}${count(Math.floor(Math.abs(m) / 60))}:${String(Math.abs(m) % 60).padStart(2, '0')}`
const D = new Intl.DateTimeFormat('en-IN', { day: '2-digit', month: 'short', year: 'numeric', timeZone: 'UTC' })
const W = new Intl.DateTimeFormat('en-IN', { weekday: 'short', timeZone: 'UTC' })
const dates = new Map<string, { date: string; weekday: string }>()
/** Making a date readable is slow, and long lists ask for the same few again and again. */
export function dateWords(d: string) {
  let known = dates.get(d)
  if (!known) {
    const at = Date.parse(`${d.slice(0, 10)}T00:00:00Z`)
    dates.set(d, (known = { date: D.format(at), weekday: W.format(at) }))
  }
  return known
}
/** A value as text, the same on the page and on paper. */
export function text(v: unknown, type: ReportCell, day?: string | null): string {
  if (v == null || v === '') return ''
  switch (type) {
    case 'Hours':
      return hours(Number(v))
    case 'Number':
    case 'Minutes':
    case 'Days':
      return count(Number(v))
    case 'Date':
      return dateWords(String(v)).date
    case 'Time':
      return String(v).slice(11, 16) + (day && String(v).slice(0, 10) > day ? ' +1' : '')
    case 'Moment':
      return `${dateWords(String(v)).date}, ${String(v).slice(11, 16)}`
    case 'YesNo':
      return v ? 'Yes' : 'No'
    default:
      return String(v)
  }
}
export const isNumber = (t: ReportCell) => t === 'Number' || t === 'Days' || t === 'Hours' || t === 'Minutes'

const TONES: Record<string, Tone> = { P: 'ok', WOP: 'ok', HOP: 'ok', '1': 'ok', Lt: 'late', EE: 'late', LE: 'late', PX: 'miss', HD: 'half', '0.5': 'half', A: 'absent', '0': 'absent', WO: 'away', HO: 'holiday' }
export const toneOf = (symbol: string): Tone => TONES[symbol] ?? 'leave'

export const TONE_COLORS: Record<string, string> = { ok: 'var(--ok)', absent: 'var(--absent)', late: 'var(--late)', holiday: 'var(--holiday)', brand: 'var(--series-1)', miss: 'var(--miss)' }

/** Minutes after midnight as "09:00". */
export const clock = hhmm
export const days = (p: Period) => daysBetween(p.from, p.to) + 1

/* --------------------------------------------------------------- downloads */

/** Fetches a file and hands it to the browser. A plain link would show an error as a page of text. */
export async function download(address: string, body?: unknown) {
  let r: Response
  try {
    r = await fetch(address, body === undefined ? {} : { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) })
  } catch {
    throw new ApiError('The server cannot be reached. Check the network and try again.', 0)
  }
  if (!r.ok) {
    const p = (await r.json().catch(() => null)) as { message?: string; field?: string } | null
    throw new ApiError(p?.message ?? 'The file could not be made. Please try again.', r.status, p?.field ?? null)
  }
  const said = r.headers.get('Content-Disposition') ?? ''
  const name = /filename\*=UTF-8''([^;]+)/.exec(said)?.[1]
  const at = URL.createObjectURL(await r.blob())
  const a = document.createElement('a')
  a.href = at
  a.download = name ? decodeURIComponent(name) : 'Report'
  a.click()
  setTimeout(() => URL.revokeObjectURL(at), 60_000)
}

export function useDownload() {
  const [busy, setBusy] = useState(false)
  const get = async (address: string, body?: unknown) => {
    setBusy(true)
    try {
      await download(address, body)
      return true
    } catch (e) {
      toast.error((e as Error).message)
      return false
    } finally {
      setBusy(false)
    }
  }
  return { busy, get }
}

/** How well a report fits what somebody typed. 0 = not at all. */
export function fits(r: ReportInfo, typed: string): number {
  const words = typed.toLowerCase().split(/\s+/).filter(Boolean)
  const title = r.title.toLowerCase()
  const rest = `${r.about} ${r.words} ${r.question} ${r.columns.map((c) => c.head).join(' ')}`.toLowerCase()
  let score = 0
  for (const w of words) {
    if (title.startsWith(w)) score += 6
    else if (title.includes(w)) score += 4
    else if (r.words.includes(w)) score += 3
    else if (rest.includes(w)) score += 1
    else return 0
  }
  return score
}
