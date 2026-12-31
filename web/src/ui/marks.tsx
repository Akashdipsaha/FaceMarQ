import { animate, useReducedMotion } from 'motion/react'
import { type CSSProperties, type ReactNode, useEffect, useRef, useState } from 'react'
import { Icon, type IconName } from './Icon.tsx'

export type Tone = 'ok' | 'late' | 'absent' | 'away' | 'leave' | 'holiday' | 'half' | 'miss' | 'brand'

const nf = new Intl.NumberFormat('en-IN')
export const count = (n: number | null | undefined) => (n == null ? '–' : nf.format(n))

/** A state in words, tinted. The colour never stands alone. */
export function Pill({ tone, icon, live, children, title }: { tone?: Tone; icon?: IconName; live?: boolean; children: ReactNode; title?: string }) {
  return (
    <span className="pill" data-tone={tone} title={title}>
      {live ? <span className="dot" data-live="true" /> : icon && <Icon name={icon} size={15} fill />}
      {children}
    </span>
  )
}

export const Dot = ({ tone, live }: { tone?: Tone; live?: boolean }) => <span className="dot" data-tone={tone} data-live={live || undefined} />
export const Tag = ({ children }: { children: ReactNode }) => <span className="tag">{children}</span>
export const Kbd = ({ children }: { children: ReactNode }) => <kbd className="kbd">{children}</kbd>

/* ------------------------------------------------------------------- people */

const initials = (name: string) => {
  const words = name.replace(/[^\p{L}\p{M}\s.]/gu, '').split(/[\s.]+/).filter(Boolean)
  const first = words[0]?.[0] ?? '?'
  const last = words.length > 1 ? (words[words.length - 1]?.[0] ?? '') : ''
  return (first + last).toUpperCase()
}

/** The same person has the same tint everywhere. */
const hue = (name: string) => [258, 295, 340, 30, 75, 150, 190, 225][[...name].reduce((h, c) => (h * 31 + c.codePointAt(0)!) >>> 0, 7) % 8]

export function Avatar({ name, src, size = 36 }: { name: string; src?: string | null; size?: number }) {
  const [broken, setBroken] = useState(false)
  useEffect(() => setBroken(false), [src])
  return (
    <span className="avatar" style={{ '--size': `${size}px`, '--hue': hue(name) } as CSSProperties} aria-hidden>
      {src && !broken ? <img src={src} alt="" loading="lazy" decoding="async" onError={() => setBroken(true)} /> : initials(name)}
    </span>
  )
}

export function Person({ name, sub, src, size = 34, mark }: { name: string; sub?: ReactNode; src?: string | null; size?: number; mark?: ReactNode }) {
  return (
    <span className="person">
      <Avatar name={name} src={src} size={size} />
      <span className="who">
        <b title={name}>
          {name}
          {mark}
        </b>
        {sub != null && <span>{sub}</span>}
      </span>
    </span>
  )
}

/* ------------------------------------------------------- notes and emptiness */

export function Note({ tone = 'brand', icon, children, action }: { tone?: Tone; icon?: IconName; children: ReactNode; action?: ReactNode }) {
  const pick: IconName = icon ?? (tone === 'absent' || tone === 'miss' ? 'warning-circle' : tone === 'late' ? 'warning' : tone === 'ok' ? 'check-circle' : 'info')
  return (
    <div className="note" data-tone={tone}>
      <Icon name={pick} size={20} fill />
      <div className="grow">{children}</div>
      {action}
    </div>
  )
}

/** What to show instead of an empty list: say what belongs here and how to add the first one. */
export function Empty({ icon = 'sparkle', title, children, action }: { icon?: IconName; title: string; children?: ReactNode; action?: ReactNode }) {
  return (
    <div className="empty">
      <div className="art">
        <Icon name={icon} size={28} />
      </div>
      <h3>{title}</h3>
      {children && <p>{children}</p>}
      {action && <div className="row wrap">{action}</div>}
    </div>
  )
}

export function Skeleton({ w = '100%', h = 16, r }: { w?: number | string; h?: number | string; r?: number }) {
  return <span className="skel" style={{ width: w, height: h, borderRadius: r }} />
}

/* ------------------------------------------------------------------ figures */

/** Counts up or down to the new value, so a change is noticed. */
export function Num({ value, format = count }: { value: number | null | undefined; format?: (n: number) => string }) {
  const ref = useRef<HTMLSpanElement>(null)
  const from = useRef<number | null>(null)
  const still = useReducedMotion()
  useEffect(() => {
    const el = ref.current
    if (!el || value == null) return
    const start = from.current
    from.current = value
    if (start == null || start === value || still || document.hidden) {
      el.textContent = format(value)
      return
    }
    const run = animate(start, value, { duration: 0.6, ease: [0.2, 0.8, 0.2, 1], onUpdate: (v) => (el.textContent = format(Math.round(v))) })
    return () => {
      run.stop()
      el.textContent = format(value)
    }
  }, [value, format, still])
  return <span ref={ref}>{value == null ? '–' : format(from.current ?? value)}</span>
}

export function Stat({ label, value, unit, detail, tone, icon, format }: { label: ReactNode; value: number | string | null | undefined; unit?: ReactNode; detail?: ReactNode; tone?: Tone; icon?: IconName; format?: (n: number) => string }) {
  return (
    <div className="stat">
      <span className="k">
        {icon ? <Icon name={icon} size={18} fill data-tone={tone} style={{ color: tone ? 'var(--tone)' : undefined }} /> : tone && <Dot tone={tone} />}
        {label}
      </span>
      <span className="v">
        {typeof value === 'string' ? value : <Num value={value} format={format} />}
        {unit && <small>{unit}</small>}
      </span>
      {detail && <span className="d">{detail}</span>}
    </div>
  )
}

export function Meter({ value, max = 100, tone, label }: { value: number; max?: number; tone?: Tone; label: string }) {
  const pct = max > 0 ? Math.max(0, Math.min(100, (value / max) * 100)) : 0
  return (
    <div className="meter" data-tone={tone} role="meter" aria-label={label} aria-valuenow={value} aria-valuemin={0} aria-valuemax={max}>
      <i style={{ transform: `scaleX(${pct / 100})` }} />
    </div>
  )
}

export type Part = { tone: Tone; value: number; label: string }

/** One bar split by state. Pair it with a Legend, or with the numbers next to it. */
export function SplitBar({ parts, height = 8 }: { parts: Part[]; height?: number }) {
  const shown = parts.filter((p) => p.value > 0)
  return (
    <div className="splitbar" style={{ '--h': `${height}px` } as CSSProperties} role="img" aria-label={shown.map((p) => `${p.label} ${count(p.value)}`).join(', ') || 'Nothing to show'}>
      {shown.map((p) => (
        <i key={p.label} data-tone={p.tone} style={{ flexGrow: p.value, flexBasis: 0 }} title={`${p.label}: ${count(p.value)}`} />
      ))}
    </div>
  )
}

export function Legend({ items }: { items: { label: string; color?: string; tone?: Tone; value?: ReactNode }[] }) {
  return (
    <div className="legend">
      {items.map((i) => (
        <span key={i.label}>
          <i data-tone={i.tone} style={i.color ? ({ '--c': i.color } as CSSProperties) : undefined} />
          {i.label}
          {i.value != null && <b className="num">{i.value}</b>}
        </span>
      ))}
    </div>
  )
}

/** Label and value pairs. Rows whose value is empty show a dash, so nothing silently disappears. */
export function DefList({ rows }: { rows: ([label: ReactNode, value: ReactNode] | null | false | undefined)[] }) {
  return (
    <dl className="deflist">
      {rows.map((r, i) =>
        r ? (
          <div key={i} style={{ display: 'contents' }}>
            <dt>{r[0]}</dt>
            <dd>{r[1] == null || r[1] === '' ? <span className="faint">–</span> : r[1]}</dd>
          </div>
        ) : null,
      )}
    </dl>
  )
}
