import { type CSSProperties, type ReactNode, useMemo, useState } from 'react'
import { useWidth } from './charts.tsx'
import { Legend, Num, count } from './marks.tsx'

export const hhmm = (m: number) => `${String(Math.floor((((m % 1440) + 1440) % 1440) / 60)).padStart(2, '0')}:${String(Math.floor(((m % 60) + 60) % 60)).padStart(2, '0')}`

export type FlowShift = { code: string; start: number; end: number; expected?: number; present?: number }

type Props = {
  /** Minutes after midnight. Null for a day that is over, which has no "now". */
  now: number | null
  /** People arriving and leaving in each of the 96 quarter hours of the day. */
  arrivals: readonly number[]
  departures: readonly number[]
  /** People the roster still expects, by quarter hour of shift start. Drawn as outlines after "now". */
  due?: readonly number[]
  shifts?: readonly FlowShift[]
  headline: { value: number | null | undefined; label: string; detail?: ReactNode }
  /** Goes to the right of the headline. */
  side?: ReactNode
  height?: number
}

/**
  The whole day on one line, midnight to midnight: arrivals rise from it, departures hang below,
  shifts are marked underneath, and night hours are shaded.
*/
export function DayFlow({ now, arrivals, departures, due, shifts = [], headline, side, height = 196 }: Props) {
  const [ref, w] = useWidth<HTMLDivElement>()
  const [at, setAt] = useState<number | null>(null)
  const base = Math.round(height * 0.62)
  const up = base - 26
  const down = height - base - 26
  const max = useMemo(() => Math.max(8, ...arrivals, ...(due ?? []), ...departures.map((d) => (d * up) / down)), [arrivals, departures, due, up, down])
  const x = (m: number) => (m / 1440) * w
  const slot = w / 96
  const bw = Math.max(1.5, slot - (slot > 7 ? 2 : 1))
  const hours = w < 560 ? [0, 6, 12, 18] : [0, 3, 6, 9, 12, 15, 18, 21]
  const lanes = useMemo(() => {
    // brackets that would overlap go to a second or third line
    const out: { s: FlowShift; from: number; to: number; lane: number }[] = []
    for (const s of [...shifts].sort((a, b) => a.start - b.start)) {
      const parts: [number, number][] = s.end > 1440 ? [[s.start, 1440], [0, s.end - 1440]] : [[s.start, s.end]]
      for (const [from, to] of parts) {
        let lane = 0
        while (out.some((o) => o.lane === lane && o.from < to && o.to > from)) lane++
        if (lane < 3) out.push({ s, from, to, lane })
      }
    }
    return out
  }, [shifts])
  const laneCount = Math.max(0, ...lanes.map((l) => l.lane + 1))
  const total = height + laneCount * 25

  return (
    <section className="panel flow">
      <div className="flow-top">
        <div className="flow-headline">
          <strong>
            <Num value={headline.value} />
          </strong>
          <div>
            <b>{headline.label}</b>
            {headline.detail && <span>{headline.detail}</span>}
          </div>
        </div>
        {side}
      </div>
      <div
        ref={ref}
        className="flow-plot"
        style={{ height: total }}
        tabIndex={0}
        role="group"
        aria-label={`Arrivals and departures through the day. ${count(arrivals.reduce((a, b) => a + b, 0))} arrivals and ${count(departures.reduce((a, b) => a + b, 0))} departures. Use the left and right arrow keys to read each quarter hour.`}
        onPointerMove={(e) => setAt(Math.max(0, Math.min(95, Math.floor((e.clientX - e.currentTarget.getBoundingClientRect().left) / Math.max(1, slot)))))}
        onPointerLeave={() => setAt(null)}
        onBlur={() => setAt(null)}
        onKeyDown={(e) => {
          const step = e.key === 'ArrowRight' ? 1 : e.key === 'ArrowLeft' ? -1 : 0
          if (!step) return
          e.preventDefault()
          setAt((i) => Math.max(0, Math.min(95, (i ?? Math.floor((now ?? 480) / 15)) + step)))
        }}
      >
        <div className="flow-light" style={{ height }} aria-hidden />
        {w > 0 && (
          <svg width={w} height={total} aria-hidden>
            {at != null && <rect x={at * slot} y={8} width={slot} height={height - 30} fill="var(--ink)" opacity={0.06} rx={3} />}
            <line x1={0} x2={w} y1={base} y2={base} className="axis-line" />
            {arrivals.map((n, i) => {
              const h = n > 0 ? Math.max(2, (n / max) * up) : 0
              const o = departures[i] ?? 0
              const d = o > 0 ? Math.max(2, (o / max) * up) : 0
              const g = now != null && i * 15 >= now ? ((due?.[i] ?? 0) / max) * up : 0
              const px = i * slot + (slot - bw) / 2
              const r = Math.min(3, bw / 3)
              return (
                <g key={i}>
                  {g > 1 && <rect x={px + 0.5} y={base - g - 1} width={Math.max(1, bw - 1)} height={g} rx={r} fill="none" stroke="var(--series-1)" strokeDasharray="2.5 2.5" opacity={0.75} />}
                  <rect className="grow-bar" x={px} y={base - 1 - h} width={bw} height={h} rx={r} fill="var(--series-1)" />
                  <rect className="grow-bar" x={px} y={base + 1} width={bw} height={d} rx={r} fill="var(--flow-out)" />
                </g>
              )
            })}
            {hours.map((h) => (
              <text key={h} x={x(h * 60) + (h ? 0 : 8)} y={height - 7} textAnchor={h ? 'middle' : 'start'} className="flow-hour">
                {hhmm(h * 60)}
              </text>
            ))}
            {lanes.map(({ s, from, to, lane }) => {
              const y = height + 9 + lane * 25
              const wide = x(to) - x(from)
              const text = `${s.code}${s.expected != null && wide > 150 ? `, ${count(s.present ?? 0)} of ${count(s.expected)}` : ''}`
              return (
                <g key={`${s.code}-${from}`}>
                  <path d={`M${x(from) + 2} ${y}v4h${Math.max(0, wide - 4)}v-4`} fill="none" stroke="var(--axis)" />
                  {wide > 34 && (
                    <text x={(x(from) + x(to)) / 2} y={y + 17} textAnchor="middle" className="flow-shift">
                      {text}
                    </text>
                  )}
                </g>
              )
            })}
            {now != null && <line x1={x(now)} x2={x(now)} y1={22} y2={height - 22} stroke="var(--ink)" strokeWidth={1} />}
          </svg>
        )}
        {now != null && w > 0 && (
          <span className="flow-now num" style={{ left: Math.max(24, Math.min(w - 24, x(now))) }}>
            {hhmm(now)}
          </span>
        )}
        {at != null && (
          <div className="chart-tip" style={at > 60 ? { right: w - at * slot + 8, top: 26 } : { left: (at + 1) * slot + 8, top: 26 }}>
            <div className="t">
              {hhmm(at * 15)} to {hhmm(at * 15 + 15)}
            </div>
            <div className="l">
              <i style={{ '--c': 'var(--series-1)' } as CSSProperties} />
              <b>{count(arrivals[at])}</b>
              <span>arrived</span>
            </div>
            <div className="l">
              <i style={{ '--c': 'var(--flow-out)' } as CSSProperties} />
              <b>{count(departures[at])}</b>
              <span>left</span>
            </div>
            {now != null && at * 15 >= now && !!due?.[at] && (
              <div className="l">
                <i style={{ '--c': 'transparent' } as CSSProperties} />
                <b>{count(due[at])}</b>
                <span>due</span>
              </div>
            )}
          </div>
        )}
      </div>
      <Legend items={[{ label: 'Arrivals', color: 'var(--series-1)' }, { label: 'Departures', color: 'var(--flow-out)' }]} />
    </section>
  )
}

/** Small figures in one line beside the headline. Each can open the list behind it. */
export function FlowFigures({ items }: { items: { label: string; value: number | null | undefined; mark?: ReactNode; onClick?: () => void }[] }) {
  return (
    <div className="flow-figures">
      {items.map((i) => {
        const inner = (
          <>
            <b className="num">
              <Num value={i.value} />
            </b>
            <span>
              {i.mark}
              {i.label}
            </span>
          </>
        )
        return i.onClick ? (
          <button key={i.label} type="button" onClick={i.onClick}>
            {inner}
          </button>
        ) : (
          <div key={i.label}>{inner}</div>
        )
      })}
    </div>
  )
}

/* ----------------------------------------------------- one person's day */

export type Span = { from: number; to: number; kind: 'work' | 'ot' | 'late' | 'early' | 'break' }
export type Tick = { at: number; dir?: 'in' | 'out' | null; title?: string; manual?: boolean }

const hatch = (c: string) => `repeating-linear-gradient(135deg, ${c} 0 2px, transparent 2px 5px)`
const KIND: Record<Span['kind'], { css: CSSProperties; name: string }> = {
  work: { css: { background: 'var(--ok)' }, name: 'At work' },
  ot: { css: { background: 'var(--series-1)' }, name: 'Overtime' },
  late: { css: { background: hatch('var(--late)') }, name: 'Late' },
  early: { css: { background: hatch('var(--late)') }, name: 'Left early' },
  break: { css: { background: 'color-mix(in srgb, var(--ok) 28%, var(--surface))' }, name: 'Break' },
}

/** Shift, time at work and every punch on one line. Minutes may run past 1440 for night shifts. */
export function DayStrip({ from, to, shift, spans = [], punches = [], now, compact }: { from: number; to: number; shift?: { from: number; to: number; label?: string } | null; spans?: Span[]; punches?: Tick[]; now?: number | null; compact?: boolean }) {
  const len = Math.max(1, to - from)
  const pos = (m: number) => `${Math.max(0, Math.min(100, ((m - from) / len) * 100))}%`
  const size = (a: number, b: number) => `${Math.max(0, ((Math.min(b, to) - Math.max(a, from)) / len) * 100)}%`
  const marks: number[] = []
  const [ref, w] = useWidth<HTMLDivElement>()
  // the smallest step that leaves room for "00:00" and a little air
  const gap = [60, 120, 180, 240, 360, 480].find((g) => (g / len) * (w || 640) >= 50) ?? 720
  for (let m = Math.ceil(from / gap) * gap; m <= to; m += gap) marks.push(m)
  return (
    <div ref={ref} className="strip" data-compact={compact || undefined}>
      <div className="strip-track">
        {shift && <span className="strip-shift" style={{ left: pos(shift.from), width: size(shift.from, shift.to) }} title={`${shift.label ?? 'Shift'} ${hhmm(shift.from)} to ${hhmm(shift.to)}`} />}
        {spans.map((s, i) => (
          <span key={i} className="strip-span" style={{ left: pos(s.from), width: size(s.from, s.to), ...KIND[s.kind].css }} title={`${KIND[s.kind].name} ${hhmm(s.from)} to ${hhmm(s.to)}`} />
        ))}
        {punches.map((p, i) => (
          <span key={i} className="strip-punch" data-manual={p.manual || undefined} style={{ left: pos(p.at) }} title={p.title ?? `${p.dir === 'in' ? 'In' : p.dir === 'out' ? 'Out' : 'Punch'} ${hhmm(p.at)}`} />
        ))}
        {now != null && now >= from && now <= to && <span className="strip-now" style={{ left: pos(now) }} />}
      </div>
      {!compact && (
        <div className="strip-hours num" aria-hidden>
          {marks.map((m) => (
            <span key={m} style={{ left: pos(m), translate: (m - from) / len < 0.04 ? '0' : (to - m) / len < 0.04 ? '-100%' : undefined }}>
              {hhmm(m)}
            </span>
          ))}
        </div>
      )}
    </div>
  )
}
