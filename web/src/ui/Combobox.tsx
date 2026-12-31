import { type ReactNode, useEffect, useId, useMemo, useRef, useState } from 'react'
import { Field, told } from './fields.tsx'
import { useFloating } from './floating.ts'
import { Icon, type IconName, Spinner } from './Icon.tsx'

export type Choice<T extends string | number = string> = {
  value: T
  label: string
  /** Second line or right-hand detail; it is searched too. */
  hint?: string
  /** Indent level, for unit trees. */
  depth?: number
  icon?: ReactNode
}

type Common<T extends string | number> = {
  label?: ReactNode
  hint?: ReactNode
  error?: string | null
  optional?: boolean
  className?: string
  options: readonly Choice<T>[]
  placeholder?: string
  icon?: IconName
  size?: 'sm' | 'md'
  disabled?: boolean
  loading?: boolean
  /** Called while typing, for lists that are searched on the server. Turn local filtering off with it. */
  onSearch?: (text: string) => void
  emptyText?: string
  'aria-label'?: string
}
type One<T extends string | number> = Common<T> & { multiple?: false; value: T | null; onChange: (v: T | null) => void; clearable?: boolean }
type Many<T extends string | number> = Common<T> & { multiple: true; value: readonly T[]; onChange: (v: T[]) => void; allLabel?: string; noun?: string }

const fold = (s: string) => s.toLowerCase().normalize('NFKD').replace(/\p{M}/gu, '')

/** Searchable list for one or many choices. */
export function Combobox<T extends string | number>(p: One<T> | Many<T>) {
  const { label, hint, error, optional, className, options, placeholder = 'Choose', icon, size, disabled, loading, onSearch, emptyText = 'Nothing matches' } = p
  const [open, setOpen] = useState(false)
  const [text, setText] = useState('')
  const [at, setAt] = useState(0)
  const box = useRef<HTMLDivElement>(null)
  const list = useRef<HTMLDivElement>(null)
  const input = useRef<HTMLInputElement>(null)
  const listId = useId()
  useFloating(box, list, open, 'bottom-start', { matchWidth: true })

  const chosen = useMemo(() => new Set<T>(p.multiple ? p.value : p.value == null ? [] : [p.value]), [p.multiple, p.value])
  const shown = useMemo(() => {
    const q = fold(text.trim())
    if (!q || onSearch) return options
    const words = q.split(/\s+/)
    return options.filter((o) => words.every((w) => fold(`${o.label} ${o.hint ?? ''}`).includes(w)))
  }, [options, text, onSearch])

  const summary = useMemo(() => {
    const first = options.find((o) => chosen.has(o.value))
    if (!p.multiple) return first?.label ?? ''
    if (!chosen.size) return p.allLabel ?? ''
    return chosen.size === 1 ? (first?.label ?? '1 chosen') : `${chosen.size} ${p.noun ?? 'chosen'}`
  }, [options, chosen, p.multiple])

  useEffect(() => {
    const el = list.current
    if (!open || !el) return
    el.showPopover?.()
    const outside = (e: PointerEvent) => {
      if (!box.current?.contains(e.target as Node) && !el.contains(e.target as Node)) close()
    }
    document.addEventListener('pointerdown', outside, true)
    return () => document.removeEventListener('pointerdown', outside, true)
  }, [open])
  useEffect(() => {
    if (!open) return
    const i = text ? 0 : Math.max(0, shown.findIndex((o) => chosen.has(o.value)))
    setAt(i)
  }, [open, text])
  useEffect(() => {
    list.current?.querySelector('[data-active="true"]')?.scrollIntoView({ block: 'nearest' })
  }, [at, open])

  const close = () => {
    setOpen(false)
    setText('')
    onSearch?.('')
  }
  const pick = (o: Choice<T> | undefined) => {
    if (!o) return
    if (p.multiple) {
      p.onChange(chosen.has(o.value) ? p.value.filter((v) => v !== o.value) : [...p.value, o.value])
      input.current?.focus()
    } else {
      p.onChange(o.value)
      close()
    }
    told(box.current)
  }
  const onKey = (e: React.KeyboardEvent) => {
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault()
      if (!open) return setOpen(true)
      setAt((i) => (i + (e.key === 'ArrowDown' ? 1 : -1) + shown.length) % Math.max(1, shown.length))
    } else if (e.key === 'Enter' && open) {
      e.preventDefault()
      pick(shown[at])
    } else if (e.key === 'Escape' && open) {
      e.preventDefault()
      e.stopPropagation()
      close()
    } else if (e.key === 'Tab') close()
    else if (e.key === 'Backspace' && !text && p.multiple && p.value.length) p.onChange(p.value.slice(0, -1))
  }

  const clear = p.multiple ? chosen.size > 0 : !!p.clearable && p.value != null
  return (
    <Field label={label} hint={hint} error={error} optional={optional} className={className}>
      {(a) => (
        <div
          ref={box}
          className="input"
          data-size={size}
          data-invalid={!!error || undefined}
          onPointerDown={(e) => {
            if (disabled || (e.target as HTMLElement).closest('button')) return
            if (e.target !== input.current) {
              e.preventDefault()
              input.current?.focus()
            }
            setOpen(true)
          }}
        >
          {icon && <Icon name={icon} size={18} />}
          <input
            ref={input}
            {...a}
            role="combobox"
            aria-expanded={open}
            aria-controls={listId}
            aria-activedescendant={open && shown[at] ? `${listId}-${at}` : undefined}
            aria-label={p['aria-label']}
            autoComplete="off"
            disabled={disabled}
            placeholder={(open && summary) || summary || placeholder}
            value={open ? text : summary}
            // looking for something changes nothing yet
            onInput={(e) => e.stopPropagation()}
            onChange={(e) => {
              setText(e.target.value)
              onSearch?.(e.target.value)
              setOpen(true)
            }}
            onKeyDown={onKey}
          />
          {loading ? (
            <Spinner size={16} />
          ) : clear && !disabled ? (
            <button type="button" aria-label="Clear" className="faint" onClick={() => (p.multiple ? p.onChange([]) : p.onChange(null), told(box.current))}>
              <Icon name="x" size={15} />
            </button>
          ) : (
            <Icon name="caret-up-down" size={16} />
          )}
          {open && (
            <div ref={list} id={listId} popover="manual" className="pop menu" role="listbox" aria-multiselectable={p.multiple || undefined} onPointerDown={(e) => e.preventDefault()}>
              {shown.slice(0, 300).map((o, i) => (
                <button
                  key={o.value}
                  id={`${listId}-${i}`}
                  type="button"
                  role="option"
                  tabIndex={-1}
                  aria-selected={chosen.has(o.value)}
                  className="menu-item"
                  data-active={i === at || undefined}
                  style={o.depth && !text ? { paddingLeft: 10 + o.depth * 18 } : undefined}
                  onPointerMove={() => i !== at && setAt(i)}
                  onClick={() => pick(o)}
                >
                  {o.icon}
                  <span className="truncate">{o.label}</span>
                  {o.hint && <span className="end">{o.hint}</span>}
                  <Icon name="check" size={16} style={{ marginLeft: o.hint ? 8 : 'auto', visibility: chosen.has(o.value) ? 'visible' : 'hidden', color: 'var(--brand-ink)' }} />
                </button>
              ))}
              {!shown.length && <div className="menu-title">{loading ? 'Searching' : emptyText}</div>}
              {shown.length > 300 && <div className="menu-title">Type to narrow down {shown.length.toLocaleString('en-IN')} results</div>}
            </div>
          )}
        </div>
      )}
    </Field>
  )
}
