import { motion } from 'motion/react'
import { type ComponentProps, type ReactNode, useEffect, useId, useRef, useState } from 'react'
import { Icon, type IconName } from './Icon.tsx'
import { IconButton } from './Button.tsx'

type Meta = {
  label?: ReactNode
  /** One short sentence that helps someone fill the field in. */
  hint?: ReactNode
  error?: string | null
  /** Marks the field as optional. Fields without it are required. */
  optional?: boolean
  className?: string
}

/** Label, hint and error around any control. The render function gets the id and aria wiring. */
export function Field({ label, hint, error, optional, className, children }: Meta & { children: (a: { id: string; 'aria-invalid'?: true; 'aria-describedby'?: string }) => ReactNode }) {
  const id = useId()
  const note = error || hint ? `${id}-n` : undefined
  return (
    <div className={`field${className ? ` ${className}` : ''}`}>
      {label && (
        <label className="lbl" htmlFor={id}>
          {label}
          {optional && <span className="opt">optional</span>}
        </label>
      )}
      {children({ id, 'aria-invalid': error ? true : undefined, 'aria-describedby': note })}
      {error ? (
        <div className="err" id={note} role="alert">
          <Icon name="warning-circle" size={16} fill />
          {error}
        </div>
      ) : (
        hint && (
          <div className="hint" id={note}>
            {hint}
          </div>
        )
      )}
    </div>
  )
}

/** Choosing from a list or a calendar tells the form that something was changed, as typing does by itself. */
export const told = (el: Element | null) => void el?.dispatchEvent(new Event('input', { bubbles: true }))

type TextProps = Meta &
  Omit<ComponentProps<'input'>, 'size' | 'onChange' | 'value'> & {
    value: string
    onChange: (value: string) => void
    icon?: IconName
    suffix?: ReactNode
    size?: 'sm' | 'md'
  }

export function TextField({ label, hint, error, optional, className, value, onChange, icon, suffix, size, type = 'text', ...rest }: TextProps) {
  const [shown, setShown] = useState(false)
  const secret = type === 'password'
  return (
    <Field label={label} hint={hint} error={error} optional={optional} className={className}>
      {(a) => (
        <div className="input" data-size={size} data-invalid={!!error || undefined}>
          {icon && <Icon name={icon} size={18} />}
          {/* a dialog can only give the focus once it is open, and looks for this mark then */}
          <input {...a} data-autofocus={rest.autoFocus || undefined} {...rest} type={secret && shown ? 'text' : type} value={value} onChange={(e) => onChange(e.target.value)} />
          {suffix && <span className="affix">{suffix}</span>}
          {secret && <IconButton icon={shown ? 'eye-slash' : 'eye'} label={shown ? 'Hide password' : 'Show password'} size="sm" onClick={() => setShown(!shown)} />}
        </div>
      )}
    </Field>
  )
}

type NumberProps = Meta &
  Omit<ComponentProps<'input'>, 'size' | 'onChange' | 'value' | 'type'> & {
    value: number | null
    onChange: (value: number | null) => void
    suffix?: ReactNode
    size?: 'sm' | 'md'
  }

export function NumberField({ value, onChange, ...rest }: NumberProps) {
  const [text, setText] = useState(value == null ? '' : String(value))
  const last = useRef(value)
  useEffect(() => {
    if (value !== last.current) {
      last.current = value
      setText(value == null ? '' : String(value))
    }
  }, [value])
  return (
    <TextField
      {...rest}
      inputMode="decimal"
      value={text}
      onChange={(t) => {
        const clean = t.replace(/[^\d.-]/g, '')
        setText(clean)
        const n = clean === '' || clean === '-' ? null : Number(clean)
        const next = n == null || Number.isNaN(n) ? null : n
        last.current = next
        onChange(next)
      }}
    />
  )
}

type AreaProps = Meta & Omit<ComponentProps<'textarea'>, 'onChange' | 'value'> & { value: string; onChange: (value: string) => void }

export function TextArea({ label, hint, error, optional, className, value, onChange, ...rest }: AreaProps) {
  return (
    <Field label={label} hint={hint} error={error} optional={optional} className={className}>
      {(a) => (
        <div className="input" data-invalid={!!error || undefined}>
          <textarea {...a} data-autofocus={rest.autoFocus || undefined} {...rest} value={value} onChange={(e) => onChange(e.target.value)} />
        </div>
      )}
    </Field>
  )
}

export type Option<T extends string | number = string> = { value: T; label: string; hint?: string; disabled?: boolean }

type SelectProps<T extends string | number> = Meta & {
  value: T | null
  onChange: (value: T) => void
  options: readonly Option<T>[]
  placeholder?: string
  icon?: IconName
  size?: 'sm' | 'md'
  disabled?: boolean
  'aria-label'?: string
}

/** Native select: best for short, fixed lists. Use Combobox when people need to search. */
export function SelectField<T extends string | number>({ label, hint, error, optional, className, value, onChange, options, placeholder, icon, size, disabled, ...rest }: SelectProps<T>) {
  return (
    <Field label={label} hint={hint} error={error} optional={optional} className={className}>
      {(a) => (
        <div className="input" data-size={size} data-invalid={!!error || undefined}>
          {icon && <Icon name={icon} size={18} />}
          <select
            {...a}
            {...rest}
            disabled={disabled}
            value={value ?? ''}
            onChange={(e) => {
              const hit = options.find((o) => String(o.value) === e.target.value)
              if (hit) onChange(hit.value)
            }}
          >
            {(placeholder || value == null) && (
              <option value="" disabled>
                {placeholder ?? 'Choose'}
              </option>
            )}
            {options.map((o) => (
              <option key={o.value} value={o.value} disabled={o.disabled}>
                {o.label}
              </option>
            ))}
          </select>
          <Icon name="caret-down" size={14} />
        </div>
      )}
    </Field>
  )
}

const pad = (n: number) => String(n).padStart(2, '0')

/** Time of day held as minutes after midnight, the unit used by shifts and rules everywhere. */
export function TimeField({ value, onChange, ...rest }: Omit<TextProps, 'type' | 'value' | 'onChange'> & { value: number | null; onChange: (minutes: number | null) => void }) {
  return (
    <TextField
      {...rest}
      type="time"
      value={value == null ? '' : `${pad(Math.floor(value / 60) % 24)}:${pad(value % 60)}`}
      onChange={(t) => {
        const [h, m] = t.split(':').map(Number)
        onChange(t === '' || h == null || m == null ? null : h * 60 + m)
      }}
    />
  )
}

export function Checkbox({ checked, indeterminate, onChange, children, disabled, 'aria-label': aria }: { checked: boolean; indeterminate?: boolean; onChange: (on: boolean) => void; children?: ReactNode; disabled?: boolean; 'aria-label'?: string }) {
  const ref = useRef<HTMLInputElement>(null)
  useEffect(() => {
    if (ref.current) ref.current.indeterminate = !!indeterminate && !checked
  }, [indeterminate, checked])
  return (
    <label className="check" onClick={(e) => e.stopPropagation()}>
      <input ref={ref} type="checkbox" checked={checked} disabled={disabled} aria-label={aria} onChange={(e) => onChange(e.target.checked)} />
      {children && <span>{children}</span>}
    </label>
  )
}

export function Switch({ checked, onChange, label, hint, disabled }: { checked: boolean; onChange: (on: boolean) => void; label: ReactNode; hint?: ReactNode; disabled?: boolean }) {
  return (
    <label className="switch">
      <input type="checkbox" role="switch" checked={checked} disabled={disabled} onChange={(e) => onChange(e.target.checked)} />
      <span className="text">
        <b>{label}</b>
        {hint && <span>{hint}</span>}
      </span>
    </label>
  )
}

/** Two to five choices that switch what is shown right below. */
export function Segmented<T extends string>({ value, onChange, options, label }: { value: T; onChange: (value: T) => void; options: readonly { value: T; label: ReactNode; icon?: IconName; count?: number }[]; label: string }) {
  const id = useId()
  return (
    <div className="seg" role="group" aria-label={label}>
      {options.map((o) => (
        <button key={o.value} type="button" aria-pressed={o.value === value} onClick={() => onChange(o.value)}>
          {o.value === value && <motion.span layoutId={`seg-${id}`} className="thumb" transition={{ duration: 0.22, ease: [0.2, 0.8, 0.2, 1] }} />}
          {o.icon && <Icon name={o.icon} size={18} fill={o.value === value} />}
          {o.label}
          {o.count != null && <span className="n num">{o.count.toLocaleString('en-IN')}</span>}
        </button>
      ))}
    </div>
  )
}

/** Search box with a clear button. */
export function Search({ value, onChange, placeholder = 'Search', size, autoFocus, width = 260 }: { value: string; onChange: (v: string) => void; placeholder?: string; size?: 'sm' | 'md'; autoFocus?: boolean; width?: number | string }) {
  return (
    <div className="input" data-size={size} style={{ width, maxWidth: '100%' }}>
      <Icon name="magnifying-glass" size={18} />
      <input type="text" role="searchbox" aria-label={placeholder} placeholder={placeholder} value={value} autoFocus={autoFocus} onChange={(e) => onChange(e.target.value)} onKeyDown={(e) => e.key === 'Escape' && value && (e.stopPropagation(), onChange(''))} />
      {value && <IconButton icon="x" label="Clear search" size="sm" onClick={() => onChange('')} />}
    </div>
  )
}
