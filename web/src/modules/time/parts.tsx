import { useFocusKey } from '@/app/focus-store'
import { useInfiniteQuery } from '@tanstack/react-query'
import { type ReactNode, useEffect, useMemo, useRef, useState } from 'react'
import { useSearchParams } from 'react-router'
import type { TaskInfo } from '@/api/platform'
import type { Counted, DayRow, DayTotals, RecalculateInput, TaskStarted } from '@/api/time'
import { type ApiError, call, fieldError, url, useApi, useSend } from '@/app/api'
import { useListChoices } from '@/app/focus'
import { type Day, addDays, daysBetween, getZone, nowMinutes, showDay, showRange, today as dayNow } from '@/lib/dates'
import { Button, Checkbox, Combobox, DateField, DayStrip, Dialog, hhmm, Meter, Note, Popover, Search, type Span, type Tick, TimeField, type Tone, count, told } from '@/ui'
import './time.css'

/* ------------------------------------------------------------- times and words */

// Asking for the time in the company's zone is slow, and long lists ask for every row. A few seconds make no difference to them.
let clock = { read: -Infinity, day: '', minutes: 0 }
function now() {
  if (performance.now() - clock.read > 5000) clock = { read: performance.now(), day: dayNow(), minutes: nowMinutes() }
  return clock
}
export const today = (): Day => now().day

/** Minutes from midnight of the day a punch counts for. After midnight it is more than 1440. */
export const minutesOf = (day: Day, at: string) => daysBetween(day, at.slice(0, 10)) * 1440 + Number(at.slice(11, 13)) * 60 + Number(at.slice(14, 16))
/** The other way round, as the server reads it. */
export const momentOf = (day: Day, minutes: number) => `${addDays(day, Math.floor(minutes / 1440))}T${hhmm(minutes)}:00`

/** "06:02", with a small +1 when it is the next morning. */
export function Clock({ day, at }: { day: Day; at: string | null | undefined }) {
  if (!at) return <span className="faint">–</span>
  const next = at.slice(0, 10) > day
  return (
    <span className="num nowrap" title={next ? 'The next morning' : undefined}>
      {at.slice(11, 16)}
      {next && <sup className="time-next-day">+1</sup>}
    </span>
  )
}
export const hours = (m: number | null | undefined) => (m == null ? '–' : `${m < 0 ? '-' : ''}${Math.floor(Math.abs(m) / 60)}:${String(Math.abs(m) % 60).padStart(2, '0')}`)
export const span = (m: number) => (m < 60 ? `${m} min` : `${Math.floor(m / 60)} h${m % 60 ? ` ${m % 60} min` : ''}`)
export const Hours = ({ of }: { of: number | null | undefined }) => (of ? <span className="num">{hours(of)}</span> : <span className="faint">–</span>)
export const days = (n: number) => (n === 1 ? '1 day' : `${count(n)} days`)
export const peopleWord = (n: number) => (n === 1 ? '1 person' : `${count(n)} people`)

export const SYMBOLS: { symbol: string; name: string; tone: Tone }[] = [
  { symbol: 'P', name: 'Present', tone: 'ok' },
  { symbol: 'Lt', name: 'Late', tone: 'late' },
  { symbol: 'EE', name: 'Left early', tone: 'late' },
  { symbol: 'LE', name: 'Late and left early', tone: 'late' },
  { symbol: 'PX', name: 'One punch only', tone: 'miss' },
  { symbol: 'HD', name: 'Half day', tone: 'half' },
  { symbol: 'A', name: 'Absent', tone: 'absent' },
  { symbol: 'WO', name: 'Weekly off', tone: 'away' },
  { symbol: 'WOP', name: 'Worked on a weekly off', tone: 'ok' },
  { symbol: 'HO', name: 'Holiday', tone: 'holiday' },
  { symbol: 'HOP', name: 'Worked on a holiday', tone: 'ok' },
  { symbol: 'OD', name: 'On duty elsewhere', tone: 'leave' },
]
const known = new Map(SYMBOLS.map((s) => [s.symbol, s]))
/** Leave prints with its own code, alone or behind the symbol of the worked half. */
export const symbolInfo = (s: string) => known.get(s) ?? { symbol: s, name: s.includes('-') ? `${known.get(s.split('-')[0]!)?.name ?? s}, with leave ${s.split('-')[1]}` : `On leave, ${s}`, tone: 'leave' as Tone }

const SHORT: Record<string, string> = { LE: 'Late, left early', WOP: 'Worked, day off', HOP: 'Worked, holiday' }

const brief = (m: number) => (m < 60 ? `${m} min` : `${hours(m)} h`)

/** A day in words. Today nobody is absent yet, and somebody inside does not lack a punch. */
export function stateOf(d: DayRow): { tone: Tone; text: string } {
  const late = d.excused ? 0 : d.lateMinutes
  const early = d.excused ? 0 : d.earlyMinutes
  if (d.atWork) return late ? { tone: 'late', text: `In, ${brief(late)} late` } : { tone: 'ok', text: 'At work' }
  if (d.symbol === 'A' && d.date === today()) return { tone: 'away', text: 'Not in yet' }
  if (d.symbol === 'Lt') return { tone: 'late', text: `${brief(late)} late` }
  if (d.symbol === 'EE') return { tone: 'late', text: `Left ${brief(early)} early` }
  const { tone, name } = symbolInfo(d.symbol)
  return { tone, text: SHORT[d.symbol] ?? name }
}

/* ------------------------------------------------------------------ the day as a line */

/** Pairs of punches as time at work, with what is late, early and after the shift. */
export function lineOf(d: DayRow): { shift: { from: number; to: number; label: string } | null; spans: Span[]; punches: Tick[]; now: number | null } {
  const end = d.shiftStart != null && d.shiftEnd != null ? d.shiftEnd + (d.shiftEnd <= d.shiftStart && d.shiftStart ? 1440 : 0) : null
  const shift = d.timed && d.shiftStart != null && end != null ? { from: d.shiftStart, to: end, label: `Shift ${d.shift}` } : null
  const at = d.punches.map((p) => minutesOf(d.date, p.at))
  const nowAt = daysBetween(d.date, today()) * 1440 + now().minutes
  const open = d.atWork && at.length ? [...at, nowAt] : at
  const spans: Span[] = []
  for (let i = 0; i + 1 < open.length; i++) {
    const [from, to] = [open[i]!, open[i + 1]!]
    if (i % 2) spans.push({ from, to, kind: 'break' })
    else if (d.overtimeMinutes && end != null && to > end && from < end) spans.push({ from, to: end, kind: 'work' }, { from: end, to, kind: 'ot' })
    else spans.push({ from, to, kind: 'work' })
  }
  if (d.lateMinutes && at.length) spans.push({ from: at[0]! - d.lateMinutes, to: at[0]!, kind: 'late' })
  if (d.earlyMinutes && at.length > 1) spans.push({ from: at.at(-1)!, to: at.at(-1)! + d.earlyMinutes, kind: 'early' })
  return { shift, spans, punches: at.map((m, i) => ({ at: m, dir: i % 2 ? 'out' : 'in', manual: d.punches[i]!.manual })), now: d.date === today() || (d.atWork && nowAt < 2160) ? nowAt : null }
}

/** The part of the clock that holds all these days, in whole hours. */
export function rangeOf(rows: readonly DayRow[]): { from: number; to: number } {
  let [from, to] = [Infinity, -Infinity]
  for (const r of rows) {
    const l = lineOf(r)
    for (const m of [...l.punches.map((p) => p.at), ...(l.shift ? [l.shift.from, l.shift.to] : [])]) [from, to] = [Math.min(from, m), Math.max(to, m)]
  }
  return to < from ? { from: 360, to: 1320 } : { from: Math.floor((from - 20) / 60) * 60, to: Math.ceil((to + 20) / 60) * 60 }
}

export function DayLine({ day, range, compact }: { day: DayRow; range: { from: number; to: number }; compact?: boolean }) {
  const l = lineOf(day)
  return <DayStrip {...range} shift={l.shift} spans={l.spans} punches={l.punches} now={l.now} compact={compact} />
}

/** Hours above a column of day lines. */
export function LineScale({ from, to, narrow }: { from: number; to: number; narrow?: boolean }) {
  const gap = (to - from > 1200 ? 360 : 240) * (narrow ? 2 : 1)
  const marks: number[] = []
  for (let m = Math.ceil(from / gap) * gap; m < to; m += gap) marks.push(m)
  return (
    <span className="time-line-scale num" aria-label="Timeline">
      {marks.map((m) => (
        <span key={m} style={{ left: `${((m - from) / (to - from)) * 100}%` }}>
          {hhmm(m).slice(0, 2)}
        </span>
      ))}
    </span>
  )
}

/* ----------------------------------------------------------------------- the address */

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
  const ids = (key: string) => params.getAll(key).map(Number).filter((n) => n > 0)
  return { get: (key: string) => params.get(key), ids, set }
}

const FILTERS = ['unit', 'department', 'designation', 'grade', 'batch', 'category'] as const
export type PeopleFilters = Partial<Record<(typeof FILTERS)[number], number[]>> & { q?: string }

export function usePeopleFilters(): PeopleFilters {
  const a = useAddress()
  const f: PeopleFilters = { q: a.get('q') ?? undefined }
  for (const key of FILTERS) f[key] = a.ids(key)
  return f
}

/** One row of filters: unit, department and search, and the less common ones behind a button. */
export function FilterBar({ children }: { children?: ReactNode }) {
  const a = useAddress()
  const lists = useListChoices()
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
  const pick = (key: string, options: { id: number; name: string }[] | undefined, all: string, noun: string, wide = false) =>
    (wide ? !!options?.length : !lists || !!options?.length) && (
      <div style={{ width: wide ? undefined : 190 }}>
        <Combobox multiple size="sm" aria-label={all} allLabel={all} noun={noun} options={(options ?? []).map((o) => ({ value: o.id, label: o.name }))} value={a.ids(key)} onChange={(v) => a.set({ [key]: v })} label={wide ? all : undefined} />
      </div>
    )
  const units = useUnits()
  const hidden = ['designation', 'grade', 'batch', 'category'].filter((k) => a.ids(k).length).length
  const any = FILTERS.some((k) => a.ids(k).length) || a.get('q')
  return (
    <div className="filters time-filters no-print">
      <Search size="sm" value={text} onChange={setText} placeholder="Name or number" width={190} />
      {(!lists || units.length > 1) && (
        <div style={{ width: 190 }}>
          <Combobox multiple size="sm" aria-label="All units" allLabel="All units" noun="units" options={units} value={a.ids('unit')} onChange={(v) => a.set({ unit: v })} />
        </div>
      )}
      {pick('department', lists?.departments, 'All departments', 'departments')}
      {children}
      <Popover
        trigger={
          <Button size="sm" kind={hidden ? 'tint' : 'quiet'} icon="sliders-horizontal">
            {hidden ? `${hidden} more` : 'More'}
          </Button>
        }
      >
        <div className="stack" style={{ padding: 16, width: 280 }}>
          {pick('designation', lists?.designations, 'All designations', 'designations', true)}
          {pick('grade', lists?.grades, 'All grades', 'grades', true)}
          {pick('batch', lists?.batches, 'All batches', 'batches', true)}
          {pick('category', lists?.categories, 'All categories', 'categories', true)}
        </div>
      </Popover>
      {any && (
        <Button
          size="sm"
          kind="quiet"
          onClick={() => {
            sent.current = ''
            setText('')
            a.set({ q: null, ...Object.fromEntries(FILTERS.map((k) => [k, null])) })
          }}
        >
          Clear filters
        </Button>
      )}
    </div>
  )
}

/** Only the unit, for lists without the other filters. */
export function UnitFilter() {
  const a = useAddress()
  const units = useUnits()
  return units.length > 1 ? (
    <div style={{ width: 190 }}>
      <Combobox multiple size="sm" aria-label="All units" allLabel="All units" noun="units" options={units} value={a.ids('unit')} onChange={(v) => a.set({ unit: v })} />
    </div>
  ) : null
}
export function useUnits() {
  const lists = useListChoices()
  return useMemo(() => tree(lists?.units ?? []), [lists])
}

/** Units in the order of the tree, indented. */
export function tree(units: readonly { id: number; name: string; parentId: number | null }[]) {
  const ids = new Set(units.map((u) => u.id))
  const out: { value: number; label: string; depth: number }[] = []
  const walk = (parent: number | null, depth: number) => {
    for (const u of units) if (parent == null ? u.parentId == null || !ids.has(u.parentId) : u.parentId === parent) out.push({ value: u.id, label: u.name, depth }), walk(u.id, depth + 1)
  }
  walk(null, 0)
  return out
}

/* ------------------------------------------------------------------------ long lists */

/** Reads a long list part by part. Call `more` when its end comes into view. */
export function usePages<P extends { rows: unknown[]; total: number }>(path: string | null, params: Parameters<typeof url>[1], size = 100, every?: number) {
  const address = path == null ? '' : url(path, { ...params, take: size })
  const focus = useFocusKey('time')
  const q = useInfiniteQuery<P, ApiError>({
    queryKey: ['time', 'pages', address, focus],
    queryFn: ({ pageParam }) => call<P>('GET', `${address}&skip=${pageParam as number}`),
    initialPageParam: 0,
    getNextPageParam: (last, all) => {
      const have = all.reduce((n, p) => n + p.rows.length, 0)
      return last.rows.length && have < last.total ? have : undefined
    },
    enabled: path != null,
    placeholderData: (before) => before,
    refetchInterval: every,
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
    }, 300)
    return () => {
      live = false
      clearTimeout(t)
    }
  }, [key, path])
  return { data: key && state.key === key ? state.data : undefined, last: key ? state.data : undefined, error: key && state.key === key ? state.error : undefined, busy: !!key && state.key !== key }
}

/* ----------------------------------------------------------------------- small parts */

/** A time that may be on the morning after. */
export function PunchTime({ label, value, onChange, error, autoFocus, night }: { label: string; value: number | null; onChange: (m: number | null) => void; error?: string; autoFocus?: boolean; /** The shift runs past midnight, so an early time means the next morning. */ night?: boolean }) {
  const next = value != null && value >= 1440
  return (
    <div className="row wrap" style={{ gap: 12, alignItems: 'flex-end' }}>
      <div style={{ width: 150 }}>
        <TimeField label={label} value={value == null ? null : value % 1440} autoFocus={autoFocus} error={error} onChange={(m) => onChange(m == null ? null : m + (value == null ? (night && m < 720 ? 1440 : 0) : next ? 1440 : 0))} />
      </div>
      <div style={{ paddingBottom: 9 }}>
        <Checkbox checked={next} onChange={(on) => onChange((value ?? 0) % 1440 + (on ? 1440 : 0))}>
          Next morning
        </Checkbox>
      </div>
    </div>
  )
}

export const REASONS = ['Forgot to punch', 'Terminal was out of order', 'Worked at another place', 'Face was not recognised', 'Wrong time on the terminal']
export function ReasonField({ value, onChange, error, options = REASONS, label = 'Reason' }: { value: string; onChange: (v: string) => void; error?: string; options?: string[]; label?: string }) {
  return (
    <div className="field">
      <div className="input" data-invalid={!!error || undefined}>
        <input aria-label={label} placeholder={`${label}, for example "${options[0]}"`} value={value} maxLength={500} onChange={(e) => onChange(e.target.value)} />
      </div>
      {error && (
        <div className="err" role="alert">
          {error}
        </div>
      )}
      <div className="row wrap" style={{ gap: 6 }}>
        {options.map((r) => (
          <button key={r} type="button" className="time-suggest" aria-pressed={value === r} onClick={(e) => (onChange(r), told(e.currentTarget))}>
            {r}
          </button>
        ))}
      </div>
    </div>
  )
}

export const ClosedNote = ({ units }: { units: readonly string[] }) =>
  units.length ? (
    <Note tone="brand" icon="lock-key">
      This month is closed for {units.length > 3 ? `${units.slice(0, 3).join(', ')} and ${units.length - 3} more` : units.join(', ')}. Its days cannot be changed there.
    </Note>
  ) : null

/** Present, absent and so on, each day counted once. */
export function totalsOf(t: DayTotals): { key: string; label: string; short: string; value: ReactNode; help: string }[] {
  const n = (v: number) => (v ? v.toLocaleString('en-IN') : <span className="faint">–</span>)
  return [
    { key: 'worked', label: 'Present', short: 'P', value: n(t.worked), help: 'Days worked, days off that were worked included. A half day counts as half.' },
    { key: 'single', label: 'One punch', short: 'PX', value: n(t.single), help: 'Days with one punch only, waiting to be corrected' },
    { key: 'absent', label: 'Absent', short: 'A', value: n(t.absent), help: 'Working days without a punch or leave' },
    { key: 'off', label: 'Weekly off', short: 'WO', value: n(t.weeklyOff), help: 'Weekly offs that were not worked' },
    { key: 'holiday', label: 'Holiday', short: 'HO', value: n(t.holiday), help: 'Holidays that were not worked' },
    { key: 'leave', label: 'Leave', short: 'L', value: n(t.leave), help: 'Days of approved leave' },
    { key: 'duty', label: 'On duty', short: 'OD', value: n(t.duty), help: 'Days on duty elsewhere' },
    { key: 'late', label: 'Late', short: 'Late', value: n(t.late), help: 'Days with a late arrival that was not excused' },
    { key: 'work', label: 'Worked', short: 'Hours', value: t.workMinutes ? hours(t.workMinutes) : n(0), help: 'Hours worked' },
    { key: 'overtime', label: 'Overtime', short: 'OT', value: t.overtimeMinutes ? hours(t.overtimeMinutes) : n(0), help: 'Hours of overtime' },
    { key: 'paid', label: 'Paid days', short: 'Paid', value: <b>{t.paid.toLocaleString('en-IN')}</b>, help: 'Days worked, paid leave, weekly offs and holidays. A day with one punch is not paid until it is corrected, unless the settings say so.' },
  ]
}

/* ------------------------------------------------------------------- working out again */

/** Shows how far a recalculation is. The page frame says when it is done. */
export function TaskBar({ id }: { id: number }) {
  const { data } = useApi<TaskInfo[]>('tasks', {}, { every: 1500 })
  const t = data?.find((x) => x.id === id)
  if (!t) return null
  return (
    <div className="stack" style={{ '--gap': '6px' } as React.CSSProperties}>
      <div className="row between sm">
        <span>{t.state === 'Running' ? t.title : (t.message ?? t.title)}</span>
        <span className="num muted">{t.state === 'Running' ? `${count(t.done)} of ${count(t.total)}` : t.state}</span>
      </div>
      <Meter value={t.state === 'Done' ? 1 : t.done} max={t.state === 'Done' ? 1 : Math.max(1, t.total)} label="Progress" tone={t.state === 'Failed' ? 'absent' : t.state === 'Done' ? 'ok' : undefined} />
    </div>
  )
}

export type RecalcFor = Partial<Omit<RecalculateInput, 'from' | 'to'>> & { from?: Day; what: string }

/** After a change of shifts or holidays: which days should follow it. */
export function RecalcDialog({ about, onClose }: { about: RecalcFor; onClose: () => void }) {
  const month = `${today().slice(0, 7)}-01`
  const [from, setFrom] = useState<Day | null>(about.from && about.from <= today() ? about.from : month)
  const [task, setTask] = useState<TaskStarted | null>(null)
  const { what: _, from: __, ...scope } = about
  const body = from ? { from, to: null, unitIds: null, shiftId: null, autoGroupId: null, calendarIds: null, ...scope } : null
  const { data } = usePreview<Counted>('time/recalculate/count', body)
  const start = useSend(() => call<TaskStarted>('POST', 'time/recalculate', body), { areas: ['tasks'], after: setTask })
  return (
    <Dialog
      open
      title={task ? 'Working it out' : 'Work out past days again?'}
      onClose={onClose}
      onSubmit={() => !task && start.mutate()}
      footer={
        task ? (
          <Button kind="primary" onClick={onClose}>
            Close
          </Button>
        ) : (
          <>
            <Button kind="quiet" onClick={onClose}>
              Only from now on
            </Button>
            <Button kind="primary" submit busy={start.isPending} disabled={!from || data?.count === 0}>
              {data ? `Work out ${peopleWord(data.count)}` : 'Work out again'}
            </Button>
          </>
        )
      }
    >
      {task ? (
        <div className="stack">
          <TaskBar id={task.taskId} />
          <p className="muted sm">You can go on working. A message appears when it is done.</p>
        </div>
      ) : (
        <div className="stack">
          <p className="muted">{about.what} Days that are already worked out keep their old figures until they are worked out again. Closed months never change.</p>
          <DateField label="From" value={from} onChange={setFrom} max={today()} error={fieldError(start.error, 'from')} hint={from ? `${showRange(from, today())}` : undefined} />
          {data?.count === 0 && <Note>Nobody is affected, so there is nothing to work out.</Note>}
        </div>
      )}
    </Dialog>
  )
}

export const when = (at: string) => {
  const local = new Date(at)
  const d = new Intl.DateTimeFormat('en-CA', { timeZone: getZone() }).format(local)
  return `${showDay(d, d.slice(0, 4) === today().slice(0, 4) ? 'short' : 'normal')}, ${hhmm(nowMinutes(local))}`
}
