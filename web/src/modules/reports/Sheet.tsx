import { useFocusKey } from '@/app/focus-store'
import { useQueries } from '@tanstack/react-query'
import { useVirtualizer } from '@tanstack/react-virtual'
import { type CSSProperties, type ReactNode, memo, useEffect, useMemo, useRef, useState } from 'react'
import { Link } from 'react-router'
import type { ReportColumn, ReportLine, ReportPage } from '@/api/reports'
import { type ApiError, call } from '@/app/api'
import { Icon, count } from '@/ui'
import { dateWords, isNumber, text, toneOf } from './lib.ts'

export const PART = 200


type Props = {
  label: string
  /** The first lines, with columns, groups and totals. */
  first: ReportPage
  /** Address of the other lines, without skip and take. */
  address: string
  sort: { key: string; desc: boolean } | null
  onSort: (key: string) => void
  linkTo?: (person: number, date: string | null) => string
  /** The first lines still belong to the choices before. */
  stale: boolean
}

/** The lines of a report. Only those on screen exist, and only the parts somebody looks at are read. */
export function Sheet({ label, first, address, sort, onSort, linkTo, stale }: Props) {
  const box = useRef<HTMLDivElement>(null)
  const phone = usePhone()
  const cols = first.columns
  const row = useMemo(() => rowHeight(first), [first])
  // where each group begins once its own line is counted
  const starts = useMemo(() => first.groups.map((g, i) => g.first + i), [first.groups])
  const total = first.total + first.groups.length
  const v = useVirtualizer({ count: total, getScrollElement: () => box.current, estimateSize: () => row, overscan: 12 })
  useEffect(() => v.measure(), [row])
  useEffect(() => void box.current?.scrollTo({ top: 0 }), [address])
  const items = v.getVirtualItems()

  const place = (index: number): { group: number } | { line: number } => {
    let lo = 0
    let hi = starts.length
    while (lo < hi) {
      const mid = (lo + hi) >> 1
      if (starts[mid]! <= index) lo = mid + 1
      else hi = mid
    }
    return starts[lo - 1] === index ? { group: lo - 1 } : { line: index - lo }
  }

  const parts = useMemo(() => {
    const need = new Set<number>()
    for (const i of [items[0]?.index ?? 0, items.at(-1)?.index ?? 0]) {
      const p = place(i)
      need.add(Math.floor(Math.min('line' in p ? p.line : first.groups[p.group]!.first, first.total - 1) / PART))
    }
    const list = [...need].filter((n) => n > 0)
    return list.length === 2 ? Array.from({ length: list[1]! - list[0]! + 1 }, (_, i) => list[0]! + i) : list
  }, [items[0]?.index, items.at(-1)?.index, starts, first.total])
  const focus = useFocusKey('reports')
  const more = useQueries({
    queries: parts.map((n) => ({
      queryKey: ['reports', 'lines', address, n, focus],
      queryFn: () => call<ReportPage>('GET', `${address}${address.includes('?') ? '&' : '?'}skip=${n * PART}&take=${PART}`),
      staleTime: 60_000,
      enabled: !stale,
    })),
  })
  const failed = more.find((m) => m.error)?.error as ApiError | undefined
  // kept while scrolling back and forth, until the choices change
  const kept = useRef<{ of: ReportPage; lines: Map<number, ReportLine> } | null>(null)
  if (kept.current?.of !== first) kept.current = { of: first, lines: new Map(first.rows.map((r, i) => [i, r])) }
  const lines = kept.current.lines
  parts.forEach((n, i) => {
    if (!lines.has(n * PART)) more[i]?.data?.rows.forEach((r, k) => lines.set(n * PART + k, r))
  })

  const pinned = useMemo(() => pins(cols, phone), [cols, phone])
  const width = cols.reduce((a, c) => a + c.width, 0)
  const style = { '--rp-cols': `${cols.map((c) => `${c.width}px`).join(' ')} minmax(0, 1fr)`, '--rp-row': `${row}px`, maxHeight: 'max(440px, calc(100dvh - 210px))' } as CSSProperties
  const shape = { cols, pinned }

  return (
    <>
      <div ref={box} className="rp-sheet" role="table" aria-label={label} aria-rowcount={total + 1} tabIndex={0} style={style} data-stale={stale || undefined}>
        <div className="rp-row rp-head" role="row" style={{ minWidth: width }}>
          {cols.map((c, i) => (
            <div key={c.key} role="columnheader" className="rp-cell" data-end={isNumber(c.type) || undefined} data-mid={middle(c) || undefined} data-pin={pinned[i] != null || undefined} data-edge={edge(pinned, i) || undefined} style={{ left: pinned[i] ?? undefined }} aria-sort={sort?.key === c.key ? (sort.desc ? 'descending' : 'ascending') : undefined} title={c.help ?? undefined}>
              {/^d\d{8}$/.test(c.key) ? (
                <span className="rp-day">
                  <small>{c.head.split(' ')[1]}</small>
                  {c.head.split(' ')[0]}
                </span>
              ) : /^(in|out)\d+$/.test(c.key) ? (
                <span>{c.head}</span>
              ) : (
                <button type="button" onClick={() => onSort(c.key)}>
                  <span>{c.head}</span>
                  {sort?.key === c.key && <Icon name={sort.desc ? 'arrow-down' : 'arrow-up'} size={13} />}
                </button>
              )}
            </div>
          ))}
        </div>
        <div role="rowgroup" style={{ height: v.getTotalSize(), minWidth: width, position: 'relative' }}>
          {items.map((i) => {
            const p = place(i.index)
            if ('group' in p) {
              const g = first.groups[p.group]!
              return (
                <SumRow key={`g${p.group}`} top={i.start} {...shape} values={g.totals} kind="group">
                  {g.title} <small>{count(g.count)}</small>
                </SumRow>
              )
            }
            return <Line key={p.line} line={lines.get(p.line)} top={i.start} odd={p.line % 2 === 1} linkTo={linkTo} {...shape} />
          })}
        </div>
        {first.totals && (
          <SumRow {...shape} values={first.totals} kind="total" width={width}>
            Total
          </SumRow>
        )}
      </div>
      <p className="sm faint rp-under" aria-live="polite">
        {failed ? `More lines could not be read. ${failed.message}` : `${count(first.total)} ${first.total === 1 ? 'line' : 'lines'}${first.people > 0 && first.people !== first.total ? ` for ${count(first.people)} ${first.people === 1 ? 'person' : 'people'}` : ''}`}
      </p>
    </>
  )
}

const middle = (c: ReportColumn) => c.type === 'Symbol' || c.type === 'YesNo' || c.type === 'Lines'
const edge = (pinned: (number | null)[], i: number) => pinned[i] != null && pinned[i + 1] == null

/** How far from the left each pinned column stays. On a phone only the name does, or there would be no room for the rest. */
function pins(cols: ReportColumn[], phone: boolean): (number | null)[] {
  if (phone) {
    const one = Math.max(0, cols.findIndex((c) => c.key === 'name'))
    return cols.map((_, i) => (i === one ? 0 : null))
  }
  let left = 0
  let open = true
  return cols.map((c) => {
    if (!c.pinned || !open) {
      open = false
      return null
    }
    const at = left
    left += c.width
    return at
  })
}

function rowHeight(page: ReportPage) {
  let most = 1
  const at = page.columns.map((c, i) => (c.type === 'Lines' ? i : -1)).filter((i) => i >= 0)
  if (at.length) for (const r of page.rows.slice(0, 50)) for (const i of at) if (typeof r.cells[i] === 'string') most = Math.max(most, (r.cells[i] as string).split('\n').length)
  return Math.max(40, most * 16 + 12)
}

type Shape = { cols: ReportColumn[]; pinned: (number | null)[] }

const Line = memo(function Line({ line, top, odd, cols, pinned, linkTo }: Shape & { line: ReportLine | undefined; top: number; odd: boolean; linkTo?: Props['linkTo'] }) {
  return (
    <div role="row" className="rp-row rp-line" data-odd={odd || undefined} style={{ transform: `translateY(${top}px)` }}>
      {cols.map((c, i) => (
        <div key={c.key} role="cell" className="rp-cell" data-end={isNumber(c.type) || undefined} data-mid={middle(c) || undefined} data-pin={pinned[i] != null || undefined} data-edge={edge(pinned, i) || undefined} style={{ left: pinned[i] ?? undefined }}>
          {line ? <Value v={line.cells[i]} c={c} line={line} linkTo={linkTo} /> : <span className="rp-wait" />}
        </div>
      ))}
    </div>
  )
})

function Value({ v, c, line, linkTo }: { v: unknown; c: ReportColumn; line: ReportLine; linkTo?: Props['linkTo'] }) {
  if (v == null || v === '') return null
  switch (c.type) {
    case 'Symbol':
      return (
        <span className="rp-symbol" data-tone={toneOf(String(v))}>
          {String(v)}
        </span>
      )
    case 'Lines':
      return <span className="rp-lines num">{String(v)}</span>
    case 'YesNo':
      return v ? <Icon name="check" size={17} label="Yes" /> : <span className="faint">No</span>
    case 'Date': {
      const d = dateWords(String(v))
      return (
        <span className="num nowrap">
          {d.date} <small className="faint">{d.weekday}</small>
        </span>
      )
    }
    case 'Time': {
      const next = line.date && String(v).slice(0, 10) > line.date
      return (
        <span className="num" title={next ? 'The next morning' : undefined}>
          {String(v).slice(11, 16)}
          {next && <sup className="rp-next">+1</sup>}
        </span>
      )
    }
    case 'Text':
      return c.key === 'name' && line.person && linkTo ? (
        <Link className="rp-name truncate" to={linkTo(line.person, line.date)} title={String(v)}>
          {String(v)}
        </Link>
      ) : (
        <span className="truncate" title={String(v)}>
          {String(v)}
        </span>
      )
    default:
      return <span className="num">{text(v, c.type)}</span>
  }
}

function SumRow({ cols, pinned, values, kind, top, width, children }: Shape & { values: unknown[]; kind: 'group' | 'total'; top?: number; width?: number; children: ReactNode }) {
  // the title runs over the columns that have nothing to add up
  const free = values.findIndex((x, i) => i > 0 && x != null)
  const over = Math.max(1, free < 0 ? cols.length : free)
  return (
    <div role="row" className={`rp-row rp-${kind === 'group' ? 'band' : 'total'}`} style={{ transform: top == null ? undefined : `translateY(${top}px)`, minWidth: width }}>
      <div role="rowheader" className="rp-cell rp-sum-name" style={{ gridColumn: `1 / span ${over}` }}>
        <span>{children}</span>
      </div>
      {cols.slice(over).map((c, i) => (
        <div key={c.key} role="cell" className="rp-cell num" data-end={isNumber(c.type) || undefined} data-mid={middle(c) || undefined} data-pin={pinned[over + i] != null || undefined}>
          {text(values[over + i], c.type === 'Minutes' ? 'Number' : c.type)}
        </div>
      ))}
    </div>
  )
}

export function usePhone() {
  const [phone, setPhone] = useState(() => matchMedia('(max-width: 700px)').matches)
  useEffect(() => {
    const m = matchMedia('(max-width: 700px)')
    const on = () => setPhone(m.matches)
    m.addEventListener('change', on)
    return () => m.removeEventListener('change', on)
  }, [])
  return phone
}
