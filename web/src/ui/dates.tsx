import { type ReactNode, useEffect, useMemo, useRef, useState } from 'react'
import { type Day, type Month, addDays, addMonths, firstOf, lastOf, monthOf, parseDay, showDay, showMonth, showRange, today, weekday, weekStart } from '../lib/dates.ts'
import { Button, IconButton } from './Button.tsx'
import { Field, told } from './fields.tsx'
import { Icon } from './Icon.tsx'
import { Popover } from './overlay.tsx'

export type Range = { from: Day; to: Day }

const DAYS = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun']

type CalProps = {
  month: Month
  onMonth: (m: Month) => void
  /** Days drawn as chosen. For a range, both ends and everything between. */
  range: { from: Day | null; to: Day | null }
  onPick: (d: Day) => void
  onHover?: (d: Day | null) => void
  min?: Day
  max?: Day
  /** Extra mark on some days, such as holidays. */
  mark?: (d: Day) => string | undefined
}

/** One month. Arrow keys move by day and week, Page Up and Page Down by month. */
export function Calendar({ month, onMonth, range, onPick, onHover, min, max, mark }: CalProps) {
  const grid = useRef<HTMLDivElement>(null)
  const start = weekStart(firstOf(month))
  const cells = Array.from({ length: 42 }, (_, i) => addDays(start, i))
  const last = lastOf(month)
  const now = today()
  const [focus, setFocus] = useState<Day>(range.from && monthOf(range.from) === month ? range.from : monthOf(now) === month ? now : firstOf(month))
  const moved = useRef(false)
  useEffect(() => {
    if (moved.current) grid.current?.querySelector<HTMLElement>(`[data-day="${focus}"]`)?.focus()
    moved.current = false
  }, [focus, month])
  const off = (d: Day) => (min != null && d < min) || (max != null && d > max)
  const go = (d: Day) => {
    if (off(d)) return
    moved.current = true
    setFocus(d)
    if (monthOf(d) !== month) onMonth(monthOf(d))
  }
  return (
    <div className="cal">
      <div className="row between cal-head">
        <IconButton icon="caret-left" size="sm" label="Previous month" onClick={() => onMonth(addMonths(month, -1))} disabled={min != null && firstOf(month) <= min} />
        <b>{showMonth(month)}</b>
        <IconButton icon="caret-right" size="sm" label="Next month" onClick={() => onMonth(addMonths(month, 1))} disabled={max != null && last >= max} />
      </div>
      <div
        ref={grid}
        className="cal-grid"
        role="grid"
        aria-label={showMonth(month)}
        onPointerLeave={() => onHover?.(null)}
        onKeyDown={(e) => {
          const step = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -7, ArrowDown: 7 }[e.key]
          if (step) go(addDays(focus, step))
          else if (e.key === 'PageUp') go(firstOf(addMonths(month, -1)))
          else if (e.key === 'PageDown') go(firstOf(addMonths(month, 1)))
          else return
          e.preventDefault()
        }}
      >
        {DAYS.map((d) => (
          <span key={d} className="cal-dow" aria-hidden>
            {d.slice(0, 2)}
          </span>
        ))}
        {cells.map((d) => {
          const inMonth = monthOf(d) === month
          const { from, to } = range
          const on = d === from || d === to
          const mid = from && to && d > from && d < to
          return (
            <button
              key={d}
              type="button"
              data-day={d}
              className="cal-day"
              data-out={!inMonth || undefined}
              data-on={on || undefined}
              data-mid={mid || undefined}
              data-start={(from && to && from !== to && d === from) || undefined}
              data-end={(from && to && from !== to && d === to) || undefined}
              data-today={d === now || undefined}
              data-rest={weekday(d) === 0 || undefined}
              aria-label={showDay(d, 'long')}
              aria-pressed={on}
              disabled={off(d)}
              title={mark?.(d)}
              tabIndex={d === focus ? 0 : -1}
              onClick={() => onPick(d)}
              onPointerEnter={() => onHover?.(d)}
            >
              <span>{Number(d.slice(8))}</span>
              {mark?.(d) && <i />}
            </button>
          )
        })}
      </div>
    </div>
  )
}

type DateProps = {
  label?: ReactNode
  hint?: ReactNode
  error?: string | null
  optional?: boolean
  className?: string
  value: Day | null
  onChange: (d: Day | null) => void
  min?: Day
  max?: Day
  size?: 'sm' | 'md'
  disabled?: boolean
  placeholder?: string
  'aria-label'?: string
}

/** Type a date the way you would write it (27/12/2026, 27 dec) or pick it from the calendar. */
export function DateField({ label, hint, error, optional, className, value, onChange, min, max, size, disabled, placeholder = 'dd/mm/yyyy', ...rest }: DateProps) {
  const [text, setText] = useState<string | null>(null)
  const [bad, setBad] = useState(false)
  const box = useRef<HTMLDivElement>(null)
  const [month, setMonth] = useState<Month>(monthOf(value ?? today()))
  const commit = () => {
    if (text == null) return
    const d = parseDay(text)
    const ok = text.trim() === '' || (d != null && !(min && d < min) && !(max && d > max))
    setBad(!ok)
    if (ok) {
      onChange(text.trim() === '' ? null : d)
      setText(null)
    }
  }
  return (
    <Field label={label} hint={hint} error={error ?? (bad ? 'Write the date as day, month, year' : null)} optional={optional} className={className}>
      {(a) => (
        <div ref={box} className="input" data-size={size} data-invalid={!!error || bad || undefined}>
          <input {...a} aria-label={rest['aria-label']} disabled={disabled} inputMode="numeric" autoComplete="off" placeholder={placeholder} value={text ?? (value ? showDay(value) : '')} onFocus={(e) => e.target.select()} onChange={(e) => (setText(e.target.value), setBad(false))} onBlur={commit} onKeyDown={(e) => e.key === 'Enter' && commit()} />
          <Popover placement="bottom-end" onOpenChange={(o) => o && setMonth(monthOf(value ?? today()))} trigger={<IconButton icon="calendar-blank" size="sm" label="Open the calendar" disabled={disabled} />}>
            {(close) => (
              <Calendar
                month={month}
                onMonth={setMonth}
                range={{ from: value, to: value }}
                min={min}
                max={max}
                onPick={(d) => {
                  setText(null)
                  setBad(false)
                  onChange(d)
                  told(box.current)
                  close()
                }}
              />
            )}
          </Popover>
        </div>
      )}
    </Field>
  )
}

/** Previous day, this day, next day: for screens that show one day at a time. */
export function DayStepper({ value, onChange, max = today(), min }: { value: Day; onChange: (d: Day) => void; min?: Day; max?: Day }) {
  const [month, setMonth] = useState(monthOf(value))
  return (
    <div className="stepper">
      <IconButton icon="caret-left" size="sm" label="Day before" disabled={min != null && value <= min} onClick={() => onChange(addDays(value, -1))} />
      <Popover onOpenChange={(o) => o && setMonth(monthOf(value))} trigger={<button type="button" className="stepper-now num">{value === today() ? `Today, ${showDay(value, 'short')}` : showDay(value, 'full')}</button>}>
        {(close) => <Calendar month={month} onMonth={setMonth} range={{ from: value, to: value }} min={min} max={max} onPick={(d) => (onChange(d), close())} />}
      </Popover>
      <IconButton icon="caret-right" size="sm" label="Day after" disabled={max != null && value >= max} onClick={() => onChange(addDays(value, 1))} />
    </div>
  )
}

export function MonthStepper({ value, onChange, max = monthOf(today()), min }: { value: Month; onChange: (m: Month) => void; min?: Month; max?: Month }) {
  const [year, setYear] = useState(Number(value.slice(0, 4)))
  return (
    <div className="stepper">
      <IconButton icon="caret-left" size="sm" label="Month before" disabled={min != null && value <= min} onClick={() => onChange(addMonths(value, -1))} />
      <Popover onOpenChange={(o) => o && setYear(Number(value.slice(0, 4)))} trigger={<button type="button" className="stepper-now num">{showMonth(value)}</button>}>
        {(close) => (
          <div className="cal">
            <div className="row between cal-head">
              <IconButton icon="caret-left" size="sm" label="Year before" onClick={() => setYear(year - 1)} />
              <b>{year}</b>
              <IconButton icon="caret-right" size="sm" label="Year after" disabled={max != null && String(year + 1) > max.slice(0, 4)} onClick={() => setYear(year + 1)} />
            </div>
            <div className="cal-months">
              {Array.from({ length: 12 }, (_, i) => `${year}-${String(i + 1).padStart(2, '0')}`).map((m) => (
                <button key={m} type="button" className="cal-month" data-on={m === value || undefined} disabled={(max != null && m > max) || (min != null && m < min)} onClick={() => (onChange(m), close())}>
                  {showMonth(m).slice(0, 3)}
                </button>
              ))}
            </div>
          </div>
        )}
      </Popover>
      <IconButton icon="caret-right" size="sm" label="Month after" disabled={max != null && value >= max} onClick={() => onChange(addMonths(value, 1))} />
    </div>
  )
}

const presets = (max: Day): { label: string; range: Range }[] => {
  const t = max
  const m = monthOf(t)
  const lm = addMonths(m, -1)
  return [
    { label: 'Today', range: { from: t, to: t } },
    { label: 'Yesterday', range: { from: addDays(t, -1), to: addDays(t, -1) } },
    { label: 'This week', range: { from: weekStart(t), to: t } },
    { label: 'Last 7 days', range: { from: addDays(t, -6), to: t } },
    { label: 'This month', range: { from: firstOf(m), to: t } },
    { label: 'Last month', range: { from: firstOf(lm), to: lastOf(lm) } },
    { label: 'Last 30 days', range: { from: addDays(t, -29), to: t } },
  ]
}

/** From and to, with the periods people ask for most on the left. */
export function RangeField({ label, value, onChange, max = today(), min, size, maxDays }: { label?: ReactNode; value: Range; onChange: (r: Range) => void; min?: Day; max?: Day; size?: 'sm' | 'md'; /** Longest period allowed. */ maxDays?: number }) {
  const [month, setMonth] = useState(monthOf(value.to))
  const [from, setFrom] = useState<Day | null>(null)
  const [over, setOver] = useState<Day | null>(null)
  const list = useMemo(() => presets(max), [max])
  const now = list.find((p) => p.range.from === value.from && p.range.to === value.to)
  const draft = from ? (over && over < from ? { from: over, to: from } : { from, to: over ?? from }) : value
  const limit = from && maxDays ? { lo: addDays(from, -(maxDays - 1)), hi: addDays(from, maxDays - 1) } : null
  return (
    <Field label={label}>
      {(a) => (
        <Popover
          onOpenChange={(o) => {
            setFrom(null)
            setOver(null)
            if (o) setMonth(monthOf(value.to))
          }}
          trigger={
            <button {...a} type="button" className="input range-btn num" data-size={size}>
              <Icon name="calendar-blank" size={18} />
              <span>{now ? <b>{now.label}</b> : null}</span>
              <span className={now ? 'faint' : undefined}>{showRange(value.from, value.to)}</span>
              <Icon name="caret-down" size={13} />
            </button>
          }
        >
          {(close) => (
            <div className="range">
              <div className="range-presets">
                {list.map((p) => (
                  <Button
                    key={p.label}
                    kind={p === now ? 'tint' : 'quiet'}
                    size="sm"
                    onClick={() => {
                      onChange(p.range)
                      close()
                    }}
                  >
                    {p.label}
                  </Button>
                ))}
              </div>
              <div>
                <Calendar
                  month={month}
                  onMonth={setMonth}
                  range={draft}
                  min={limit && (!min || limit.lo > min) ? limit.lo : min}
                  max={limit && limit.hi < max ? limit.hi : max}
                  onHover={from ? setOver : undefined}
                  onPick={(d) => {
                    if (!from) return setFrom(d)
                    onChange(d < from ? { from: d, to: from } : { from, to: d })
                    close()
                  }}
                />
                <p className="faint sm center" style={{ paddingBottom: 4 }}>
                  {from ? 'Now choose the last day' : 'Choose the first day'}
                </p>
              </div>
            </div>
          )}
        </Popover>
      )}
    </Field>
  )
}
