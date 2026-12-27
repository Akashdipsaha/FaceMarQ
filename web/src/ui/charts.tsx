import { type CSSProperties, type ReactNode, useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { Link } from 'react-router'
import { IconButton } from './Button.tsx'
import { Legend, type Tone, count } from './marks.tsx'

export type Series = { name: string; color: string }
type Row = { label: string; /** Longer label for the tooltip and the table. */ full?: string; values: (number | null)[] }

/* ---------------------------------------------------------------- plumbing */

export function useWidth<T extends HTMLElement>() {
  const ref = useRef<T>(null)
  const [w, setW] = useState(0)
  useEffect(() => {
    const el = ref.current
    if (!el) return
    const ro = new ResizeObserver(([e]) => setW(Math.floor(e!.contentRect.width)))
    ro.observe(el)
    return () => ro.disconnect()
  }, [])
  return [ref, w] as const
}

/** Round axis values that people can read at a glance: 0, 50, 100, 150. */
export function ticks(max: number, want = 4) {
  if (max <= 0) return [0, 1]
  const raw = max / want
  const mag = 10 ** Math.floor(Math.log10(raw))
  const step = Math.max([1, 2, 2.5, 5, 10].map((m) => m * mag).find((s) => s >= raw)!, max >= want ? 1 : 0)
  const out = [0]
  while (out[out.length - 1]! < max - 1e-9) out.push(+(out.length * step).toFixed(6))
  return out
}

/** Skips labels that would touch each other. */
const every = (n: number, w: number, each: number) => Math.max(1, Math.ceil((n * each) / Math.max(1, w)))

function Tip({ x, width, children }: { x: number; width: number; children: ReactNode }) {
  const ref = useRef<HTMLDivElement>(null)
  const [left, setLeft] = useState(x)
  useEffect(() => {
    const w = ref.current?.offsetWidth ?? 0
    setLeft(x + 14 + w > width ? Math.max(0, x - w - 14) : x + 14)
  }, [x, width, children])
  return (
    <div ref={ref} className="chart-tip" style={{ left, top: 6 }}>
      {children}
    </div>
  )
}

function TipRows({ row, series, format, total }: { row: Row; series: Series[]; format: (n: number) => string; total?: boolean }) {
  const sum = row.values.reduce<number>((a, v) => a + (v ?? 0), 0)
  return (
    <>
      <div className="t">{row.full ?? row.label}</div>
      {series.map((s, i) => (
        <div key={s.name} className="l">
          <i style={{ '--c': s.color } as CSSProperties} />
          <b>{row.values[i] == null ? '–' : format(row.values[i]!)}</b>
          <span>{s.name}</span>
        </div>
      ))}
      {total && series.length > 1 && (
        <div className="l">
          <i style={{ '--c': 'transparent' } as CSSProperties} />
          <b>{format(sum)}</b>
          <span>in all</span>
        </div>
      )}
    </>
  )
}

/** Every chart carries its legend and the same numbers as a table. */
export function ChartFrame({ label, legend, head, rows, children }: { label: string; legend?: ReactNode; head: string[]; rows: (string | number | null)[][]; children: ReactNode }) {
  const [table, setTable] = useState(false)
  return (
    <figure className="chart" aria-label={label}>
      <div className="row between no-print" style={{ minHeight: 34 }}>
        {legend ?? <span />}
        <IconButton icon={table ? 'chart-bar' : 'table'} label={table ? 'Show the chart' : 'Show the numbers'} size="sm" onClick={() => setTable(!table)} />
      </div>
      {table ? (
        <div className="table-wrap" style={{ '--table-max': '320px' } as CSSProperties}>
          <table className="table" data-dense="true">
            <caption className="sr">{label}</caption>
            <thead>
              <tr>
                {head.map((h, i) => (
                  <th key={h} data-align={i ? 'right' : undefined}>
                    {h}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {rows.map((r, i) => (
                <tr key={i}>
                  {r.map((c, n) => (
                    <td key={n} data-align={n ? 'right' : undefined}>
                      {typeof c === 'number' ? count(c) : (c ?? '–')}
                    </td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ) : (
        children
      )}
    </figure>
  )
}

/** Pointer and arrow keys both move the same highlight. */
function usePick(n: number, slot: (x: number) => number) {
  const [at, setAt] = useState<number | null>(null)
  const clamp = (i: number) => Math.max(0, Math.min(n - 1, i))
  return {
    at: at != null && at < n ? at : null,
    bind: {
      tabIndex: 0,
      onPointerMove: (e: React.PointerEvent) => setAt(clamp(slot(e.clientX - e.currentTarget.getBoundingClientRect().left))),
      onPointerLeave: () => setAt(null),
      onBlur: () => setAt(null),
      onKeyDown: (e: React.KeyboardEvent) => {
        const step = e.key === 'ArrowRight' ? 1 : e.key === 'ArrowLeft' ? -1 : 0
        if (step) {
          e.preventDefault()
          setAt((i) => clamp(i == null ? (step > 0 ? 0 : n - 1) : i + step))
        } else if (e.key === 'Escape') setAt(null)
      },
    },
  }
}

/** Top-rounded bar; the end that carries the value is the rounded one. */
const bar = (x: number, y: number, w: number, h: number, r = 4) => {
  const k = Math.min(r, w / 2, h)
  return h <= 0 ? '' : `M${x} ${y + h}V${y + k}Q${x} ${y} ${x + k} ${y}H${x + w - k}Q${x + w} ${y} ${x + w} ${y + k}V${y + h}Z`
}

type XY = { label: string; data: Row[]; series: Series[]; height?: number; format?: (n: number) => string; axis?: string; onPick?: (index: number) => void }

/* ----------------------------------------------------------------- columns */

/** Amounts by day, week or month. Stacked when the series are parts of a whole. */
export function Columns({ label, data, series, height = 230, format = count, stacked, axis = 'Day', onPick }: XY & { stacked?: boolean }) {
  const [ref, w] = useWidth<HTMLDivElement>()
  const pad = { l: 40, r: 6, t: 10, b: 26 }
  const top = Math.max(0, ...data.map((d) => (stacked ? d.values.reduce<number>((a, v) => a + (v ?? 0), 0) : Math.max(0, ...d.values.map((v) => v ?? 0)))))
  const ys = ticks(top)
  const max = ys[ys.length - 1]!
  const iw = Math.max(0, w - pad.l - pad.r)
  const ih = height - pad.t - pad.b
  const slot = data.length ? iw / data.length : 0
  const y = (v: number) => pad.t + ih - (v / max) * ih
  const pick = usePick(data.length, (x) => Math.floor((x - pad.l) / Math.max(1, slot)))
  const groups = stacked ? 1 : series.length
  const bw = Math.max(2, Math.min(24, (slot * 0.68 - (groups - 1) * 2) / groups))
  const skip = every(data.length, iw, 46)
  return (
    <ChartFrame label={label} head={[axis, ...series.map((s) => s.name)]} rows={data.map((d) => [d.full ?? d.label, ...d.values])} legend={series.length > 1 ? <Legend items={series.map((s) => ({ label: s.name, color: s.color }))} /> : undefined}>
      <div ref={ref} style={{ height }}>
        {w > 0 && (
          <svg width={w} height={height} role="group" aria-label={`${label}. Use the left and right arrow keys to read each value.`} style={{ cursor: onPick ? 'pointer' : undefined }} onClick={() => pick.at != null && onPick?.(pick.at)} {...pick.bind}>
            {ys.map((t) => (
              <g key={t}>
                <line className={t ? 'grid-line' : 'axis-line'} x1={pad.l} x2={w - pad.r} y1={y(t)} y2={y(t)} />
                <text x={pad.l - 8} y={y(t) + 4.5} textAnchor="end">
                  {format(t)}
                </text>
              </g>
            ))}
            {pick.at != null && <rect x={pad.l + pick.at * slot} y={pad.t} width={slot} height={ih} fill="var(--hover)" rx={6} />}
            {data.map((d, i) => {
              const mid = pad.l + slot * (i + 0.5)
              let base = 0
              return (
                <g key={i}>
                  {d.values.map((v, s) => {
                    if (!v) return null
                    if (stacked) {
                      const y0 = y(base)
                      base += v
                      const lastPart = d.values.slice(s + 1).every((n) => !n)
                      const h = Math.max(1, y0 - y(base) - (s && base !== v ? 2 : 0))
                      return <path key={s} d={bar(mid - bw / 2, y(base), bw, h, lastPart ? 4 : 0)} fill={series[s]!.color} />
                    }
                    const x = mid - (groups * bw + (groups - 1) * 2) / 2 + s * (bw + 2)
                    return <path key={s} d={bar(x, y(v), bw, y(0) - y(v))} fill={series[s]!.color} />
                  })}
                  {i % skip === 0 && (
                    <text x={mid} y={height - 7} textAnchor="middle">
                      {d.label}
                    </text>
                  )}
                </g>
              )
            })}
          </svg>
        )}
        {pick.at != null && data[pick.at] && (
          <Tip x={pad.l + slot * (pick.at + 0.5)} width={w}>
            <TipRows row={data[pick.at]!} series={series} format={format} total={stacked} />
          </Tip>
        )}
      </div>
    </ChartFrame>
  )
}

/* ------------------------------------------------------------------- lines */

/** A trend. `zero={false}` lets the axis start near the data, for percentages that barely move. */
export function Lines({ label, data, series, height = 230, format = count, axis = 'Day', zero = true, onPick }: XY & { zero?: boolean }) {
  const [ref, w] = useWidth<HTMLDivElement>()
  const pad = { l: 44, r: 14, t: 12, b: 26 }
  const all = data.flatMap((d) => d.values.filter((v): v is number => v != null))
  const hi = Math.max(1, ...all)
  const lo = zero || !all.length ? 0 : Math.max(0, Math.floor((Math.min(...all) - (hi - Math.min(...all)) * 0.25) / 5) * 5)
  const ys = ticks(hi - lo).map((t) => t + lo)
  const max = ys[ys.length - 1]!
  const iw = Math.max(0, w - pad.l - pad.r)
  const ih = height - pad.t - pad.b
  const step = data.length > 1 ? iw / (data.length - 1) : 0
  const x = (i: number) => pad.l + (data.length > 1 ? i * step : iw / 2)
  const y = (v: number) => pad.t + ih - ((v - lo) / (max - lo)) * ih
  const pick = usePick(data.length, (px) => Math.round((px - pad.l) / Math.max(1, step)))
  const skip = every(data.length, iw, 52)
  const paths = useMemo(
    () =>
      series.map((_, s) => {
        let d = ''
        let open = false
        data.forEach((row, i) => {
          const v = row.values[s]
          if (v == null) open = false
          else {
            d += `${open ? 'L' : 'M'}${x(i).toFixed(1)} ${y(v).toFixed(1)}`
            open = true
          }
        })
        return d
      }),
    [data, w, max, lo, height],
  )
  return (
    <ChartFrame label={label} head={[axis, ...series.map((s) => s.name)]} rows={data.map((d) => [d.full ?? d.label, ...d.values.map((v) => (v == null ? null : format(v)))])} legend={series.length > 1 ? <Legend items={series.map((s) => ({ label: s.name, color: s.color }))} /> : undefined}>
      <div ref={ref} style={{ height }}>
        {w > 0 && (
          <svg width={w} height={height} role="group" aria-label={`${label}. Use the left and right arrow keys to read each value.`} style={{ cursor: onPick ? 'pointer' : undefined }} onClick={() => pick.at != null && onPick?.(pick.at)} {...pick.bind}>
            {ys.map((t, i) => (
              <g key={t}>
                <line className={i ? 'grid-line' : 'axis-line'} x1={pad.l} x2={w - pad.r} y1={y(t)} y2={y(t)} />
                <text x={pad.l - 8} y={y(t) + 4.5} textAnchor="end">
                  {format(t)}
                </text>
              </g>
            ))}
            {data.map(
              (d, i) =>
                i % skip === 0 && (
                  <text key={i} x={x(i)} y={height - 7} textAnchor="middle">
                    {d.label}
                  </text>
                ),
            )}
            {pick.at != null && <line x1={x(pick.at)} x2={x(pick.at)} y1={pad.t} y2={pad.t + ih} stroke="var(--axis)" />}
            {paths.map((d, s) => (
              <path key={s} d={d} fill="none" stroke={series[s]!.color} strokeWidth={2} strokeLinejoin="round" strokeLinecap="round" />
            ))}
            {series.map((sr, s) => {
              const i = pick.at ?? data.findLastIndex((r) => r.values[s] != null)
              const v = data[i]?.values[s]
              return v == null ? null : <circle key={s} cx={x(i)} cy={y(v)} r={4.5} fill={sr.color} stroke="var(--surface)" strokeWidth={2} />
            })}
          </svg>
        )}
        {pick.at != null && data[pick.at] && (
          <Tip x={x(pick.at)} width={w}>
            <TipRows row={data[pick.at]!} series={series} format={format} />
          </Tip>
        )}
      </div>
    </ChartFrame>
  )
}

/* ---------------------------------------------------------------- bar list */

export type BarRow = { key: string | number; label: ReactNode; value: number; detail?: ReactNode; to?: string; tone?: Tone }

/** Ranked amounts with their names. The number is always written out. */
export function BarList({ rows, format = count, max, color = 'var(--series-1)' }: { rows: BarRow[]; format?: (n: number) => string; max?: number; color?: string }) {
  const top = max ?? Math.max(1, ...rows.map((r) => r.value))
  return (
    <ul className="barlist">
      {rows.map((r) => {
        const inner = (
          <>
            <span className="row between" style={{ gap: 12 }}>
              <span className="truncate">{r.label}</span>
              <span className="num nowrap">
                <b>{format(r.value)}</b>
                {r.detail && <span className="faint sm"> {r.detail}</span>}
              </span>
            </span>
            <span className="track" aria-hidden>
              <i data-tone={r.tone} style={{ width: `${Math.max(r.value > 0 ? 1.5 : 0, (r.value / top) * 100)}%`, background: r.tone ? 'var(--tone)' : color }} />
            </span>
          </>
        )
        return (
          <li key={r.key}>
            {r.to ? (
              <Link to={r.to} viewTransition>
                {inner}
              </Link>
            ) : (
              <div>{inner}</div>
            )}
          </li>
        )
      })}
    </ul>
  )
}

/* --------------------------------------------------------------- heat grid */

/** How busy each hour of each day is. One hue, light to dark. */
export function HeatGrid({ label, rows, cols, values, format = count, rowHead = 'Day', noun = '' }: { label: string; rows: string[]; cols: string[]; values: number[][]; format?: (n: number) => string; rowHead?: string; noun?: string }) {
  const [at, setAt] = useState<[number, number] | null>(null)
  const [ref, w] = useWidth<HTMLDivElement>()
  const max = Math.max(1, ...values.flat())
  const level = useCallback((v: number) => (v <= 0 ? 0 : Math.min(5, 1 + Math.floor((v / max) * 4.999))), [max])
  const left = 54
  const cw = Math.max(0, (w - left) / Math.max(1, cols.length))
  const ch = Math.min(30, Math.max(20, cw))
  const skip = every(cols.length, w - left, 34)
  return (
    <ChartFrame
      label={label}
      head={[rowHead, ...cols]}
      rows={rows.map((r, i) => [r, ...(values[i] ?? [])])}
      legend={
        <span className="row sm muted" style={{ gap: 6 }}>
          Fewer
          {[0, 1, 2, 3, 4, 5].map((i) => (
            <i key={i} style={{ width: 13, height: 13, borderRadius: 3.5, background: `var(--heat-${i})` }} />
          ))}
          More
        </span>
      }
    >
      <div ref={ref} style={{ height: rows.length * ch + 24 }} onPointerLeave={() => setAt(null)}>
        {w > 0 && (
          <svg width={w} height={rows.length * ch + 24} aria-label={label} role="img">
            {rows.map((r, i) => (
              <g key={r}>
                <text x={left - 10} y={i * ch + ch / 2 + 4.5} textAnchor="end">
                  {r}
                </text>
                {cols.map((c, n) => {
                  const v = values[i]?.[n] ?? 0
                  const on = at?.[0] === i && at[1] === n
                  return <rect key={c} x={left + n * cw + 1} y={i * ch + 1} width={Math.max(1, cw - 2)} height={ch - 2} rx={4} fill={`var(--heat-${level(v)})`} stroke={on ? 'var(--ink)' : 'none'} strokeWidth={1.5} onPointerEnter={() => setAt([i, n])} />
                })}
              </g>
            ))}
            {cols.map(
              (c, n) =>
                n % skip === 0 && (
                  <text key={c} x={left + n * cw + cw / 2} y={rows.length * ch + 18} textAnchor="middle">
                    {c}
                  </text>
                ),
            )}
          </svg>
        )}
        {at && (
          <Tip x={left + (at[1] + 0.5) * cw} width={w}>
            <div className="t">
              {rows[at[0]]}, {cols[at[1]]}
            </div>
            <div className="l">
              <b>{format(values[at[0]]?.[at[1]] ?? 0)}</b>
              <span>{noun}</span>
            </div>
          </Tip>
        )}
      </div>
    </ChartFrame>
  )
}

/** Tiny trend for a table cell. The number it belongs to is written next to it. */
export function Spark({ values, width = 84, height = 24, color = 'var(--series-1)' }: { values: number[]; width?: number; height?: number; color?: string }) {
  if (values.length < 2) return null
  const lo = Math.min(...values)
  const hi = Math.max(...values)
  const y = (v: number) => (hi === lo ? height / 2 : height - 3 - ((v - lo) / (hi - lo)) * (height - 6))
  const x = (i: number) => 2 + (i / (values.length - 1)) * (width - 6)
  return (
    <svg width={width} height={height} aria-hidden>
      <path d={values.map((v, i) => `${i ? 'L' : 'M'}${x(i).toFixed(1)} ${y(v).toFixed(1)}`).join('')} fill="none" stroke={color} strokeWidth={2} strokeLinecap="round" strokeLinejoin="round" />
      <circle cx={x(values.length - 1)} cy={y(values[values.length - 1]!)} r={2.6} fill={color} />
    </svg>
  )
}
