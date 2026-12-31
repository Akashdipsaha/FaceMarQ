import { motion } from 'motion/react'
import { createContext, type ReactNode, useContext, useEffect, useId, useRef, useState } from 'react'
import { NavLink } from 'react-router'
import { Button } from './Button.tsx'
import { Icon, type IconName } from './Icon.tsx'

/** The sign of the area a page belongs to. The frame of the app sets it. */
export const PageSign = createContext<IconName | null>(null)

export function Page({ title, lead, actions, children, back, wide }: { title: ReactNode; lead?: ReactNode; actions?: ReactNode; children: ReactNode; back?: { to: string; label: string }; wide?: boolean }) {
  const sign = useContext(PageSign)
  useEffect(() => {
    if (typeof title === 'string') document.title = `${title} · FaceMarQ`
  }, [title])
  return (
    <div className="page" style={wide ? { maxWidth: 'none' } : undefined}>
      <header className="page-head">
        <div style={{ minWidth: 0 }}>
          {back && (
            <NavLink to={back.to} className="link sm row no-print" style={{ gap: 5, marginBottom: 4 }}>
              <Icon name="arrow-left" size={15} />
              {back.label}
            </NavLink>
          )}
          <div className="page-title">
            {/* a person has a picture of their own there */}
            {sign && typeof title === 'string' && (
              <span className="page-sign" aria-hidden>
                <Icon name={sign} size={26} fill />
              </span>
            )}
            <div style={{ minWidth: 0 }}>
              <h1>{title}</h1>
              {lead && <p className="lead">{lead}</p>}
            </div>
          </div>
        </div>
        {actions && <div className="page-actions no-print">{actions}</div>}
      </header>
      {children}
    </div>
  )
}

type PanelProps = {
  title?: ReactNode
  sub?: ReactNode
  actions?: ReactNode
  children?: ReactNode
  /** No padding: for tables and lists that run edge to edge. */
  flush?: boolean
  foot?: ReactNode
  className?: string
  id?: string
}
export function Panel({ title, sub, actions, children, flush, foot, className = '', id }: PanelProps) {
  return (
    <section className={`panel ${flush ? 'clip' : ''} ${className}`} id={id}>
      {(title || actions) && (
        <header className="panel-head">
          <div style={{ minWidth: 0 }}>
            {title && <h2>{title}</h2>}
            {sub && <div className="sub">{sub}</div>}
          </div>
          {actions && <div className="row wrap no-print" style={{ gap: 8 }}>{actions}</div>}
        </header>
      )}
      {children != null && <div className={`panel-body${flush ? ' flush' : ''}`}>{children}</div>}
      {foot && <footer className="panel-foot">{foot}</footer>}
    </section>
  )
}

/** Sections of one page, held in the page's own state. */
export function Tabs<T extends string>({ value, onChange, tabs, label }: { value: T; onChange: (v: T) => void; label: string; tabs: readonly { value: T; label: ReactNode; icon?: IconName; count?: number; hidden?: boolean }[] }) {
  const id = useId()
  const shown = tabs.filter((t) => !t.hidden)
  return (
    <div
      className="tabs"
      role="tablist"
      aria-label={label}
      onKeyDown={(e) => {
        const step = e.key === 'ArrowRight' ? 1 : e.key === 'ArrowLeft' ? -1 : 0
        if (!step) return
        const i = shown.findIndex((t) => t.value === value)
        const next = shown[(i + step + shown.length) % shown.length]!
        onChange(next.value)
        ;(e.currentTarget.querySelector(`[data-tab="${next.value}"]`) as HTMLElement | null)?.focus()
      }}
    >
      {shown.map((t) => (
        <button key={t.value} type="button" role="tab" data-tab={t.value} aria-selected={t.value === value} tabIndex={t.value === value ? 0 : -1} onClick={() => onChange(t.value)}>
          {t.icon && <Icon name={t.icon} size={19} fill={t.value === value} />}
          {t.label}
          {t.count != null && <span className="tag num">{t.count.toLocaleString('en-IN')}</span>}
          {t.value === value && <motion.span className="bar" layoutId={`tab-${id}`} transition={{ duration: 0.22, ease: [0.2, 0.8, 0.2, 1] }} />}
        </button>
      ))}
    </div>
  )
}

export function Steps({ steps, at }: { steps: string[]; at: number }) {
  return (
    <ol className="steps">
      {steps.map((s, i) => (
        <li key={s} aria-current={i === at ? 'step' : undefined} data-done={i < at || undefined}>
          {s}
        </li>
      ))}
    </ol>
  )
}

/** Drop a file or press to choose one. */
export function FileDrop({ accept, onFile, title, hint, busy }: { accept: string; onFile: (f: File) => void; title: string; hint?: ReactNode; busy?: boolean }) {
  const input = useRef<HTMLInputElement>(null)
  const [over, setOver] = useState(false)
  return (
    <div
      className="drop"
      data-over={over || undefined}
      onDragOver={(e) => {
        e.preventDefault()
        setOver(true)
      }}
      onDragLeave={() => setOver(false)}
      onDrop={(e) => {
        e.preventDefault()
        setOver(false)
        const f = e.dataTransfer.files[0]
        if (f && !busy) onFile(f)
      }}
      onClick={() => !busy && input.current?.click()}
    >
      <Icon name="upload-simple" size={30} style={{ color: 'var(--brand-ink)' }} />
      <h3>{title}</h3>
      {hint && <p className="sm">{hint}</p>}
      <Button size="sm" busy={busy} onClick={(e) => (e.stopPropagation(), input.current?.click())}>
        Choose a file
      </Button>
      <input
        ref={input}
        type="file"
        accept={accept}
        hidden
        onChange={(e) => {
          const f = e.target.files?.[0]
          e.target.value = ''
          if (f) onFile(f)
        }}
      />
    </div>
  )
}
