import { type ReactNode, useState } from 'react'
import type { RequestCheck, RequestInput, RequestKind } from '@/api/requests'
import { type ApiError, fieldError, useChoices } from '@/app/api'
import { type Day, addDays, daysBetween, monthOf, showDay, showRange, today } from '@/lib/dates'
import { Calendar, Checkbox, hhmm, Icon, SelectField, Switch, TimeField } from '@/ui'
import { gap, usePreview, Words } from './parts'
import { days, KINDS, kinds, names, num, shiftHours } from './words'

export const blank = (kind: RequestKind, day: Day | null = null): RequestInput => ({ kind, firstDay: day, lastDay: day, halfDay: false, leaveTypeId: null, inAt: null, outAt: null, shiftId: null, reason: '' })

/** What the server can check already, or null while something is missing that nobody forgot yet. */
export function ready(x: RequestInput): RequestInput | null {
  if (!x.firstDay) return null
  if (x.kind === 'Leave' && !x.leaveTypeId) return null
  if (x.kind === 'MissedPunch' && x.inAt == null && x.outAt == null) return null
  if (x.kind === 'ShiftChange' && !x.shiftId) return null
  return { ...x, reason: null }
}

const REASONS: Record<RequestKind, readonly string[]> = {
  Leave: ['Family matter', 'Not well', 'Personal work', 'Festival', 'Travel'],
  MissedPunch: ['Forgot to punch', 'Terminal did not work', 'Face was not recognised', 'Worked at another gate'],
  LateOrEarly: ['Bus or train was late', 'Doctor’s appointment', 'Not well', 'Family matter'],
  Duty: ['Customer visit', 'Supplier visit', 'Training', 'Work at another unit', 'Bank or government office'],
  ShiftChange: ['Family matter', 'Exchanged with a colleague', 'Transport', 'Studies'],
}

export type LeaveChoice = { id: number; code: string; name: string; /** Days left, or null when no balance is kept. */ left?: number | null; kept?: boolean }

/** The five kinds as large buttons. */
export function KindTiles({ onPick, only = kinds }: { onPick: (k: RequestKind) => void; only?: RequestKind[] }) {
  return (
    <div className="rq-kinds">
      {only.map((k) => (
        <button key={k} type="button" className="rq-kind" data-tone={KINDS[k].tone} onClick={() => onPick(k)}>
          <span className="rq-badge">
            <Icon name={KINDS[k].icon} size={22} fill />
          </span>
          <span>
            <b>{KINDS[k].ask}</b>
            <small>{KINDS[k].help}</small>
          </span>
        </button>
      ))}
    </div>
  )
}

/** One day, or the first and last day with two presses on the same calendar. */
function DayPick({ value, onChange, range, min, max, error }: { value: { from: Day | null; to: Day | null }; onChange: (from: Day, to: Day) => void; range?: boolean; min?: Day; max: Day; error?: string }) {
  const [month, setMonth] = useState(monthOf(value.from ?? today()))
  const [start, setStart] = useState<Day | null>(null)
  const [over, setOver] = useState<Day | null>(null)
  const pick = (d: Day) => {
    if (range && start && d > start) onChange(start, d), setStart(null)
    else onChange(d, d), setStart(range ? d : null)
  }
  const shown = start && over && over > start ? { from: start, to: over } : value
  return (
    <div className="stack" style={gap(6)}>
      <div className="rq-calendar">
        <Calendar month={month} onMonth={setMonth} range={shown} onPick={pick} onHover={range ? setOver : undefined} min={min} max={max} />
      </div>
      <div className="rq-picked" aria-live="polite">
        {error ? (
          <span className="err" role="alert">
            <Icon name="warning-circle" size={16} fill />
            {error}
          </span>
        ) : value.from && value.to ? (
          <>
            <b>{value.from === value.to ? showDay(value.from, 'full') : showRange(value.from, value.to)}</b>
            {start && <span className="faint sm">Press the last day too if it is longer</span>}
          </>
        ) : (
          <span className="faint">{range ? 'Press the first day, then the last' : 'Press the day'}</span>
        )}
      </div>
    </div>
  )
}

/** Everything about one request except who it is for. Shared by the employee's own page and the office. */
export function RequestFields({ value: x, onChange, leave, error, check, day, autoFocus }: { value: RequestInput; onChange: (x: RequestInput) => void; leave: LeaveChoice[]; error: ApiError | null | undefined; check: ReactNode; /** What is known about the chosen day. */ day?: { info: ReactNode; night: boolean } | null; autoFocus?: boolean }) {
  const lists = useChoices()
  const set = (part: Partial<RequestInput>) => onChange({ ...x, ...part })
  const err = (f: string) => fieldError(error, f)
  const single = x.kind === 'MissedPunch' || x.kind === 'LateOrEarly'
  const dates = (
    <DayPick
      key={x.kind}
      range={!single}
      value={{ from: x.firstDay, to: x.lastDay }}
      onChange={(firstDay, lastDay) => set({ firstDay, lastDay, halfDay: x.halfDay && firstDay === lastDay })}
      max={x.kind === 'MissedPunch' ? today() : addDays(today(), 365)}
      error={err('firstDay') ?? err('lastDay')}
    />
  )
  return (
    // the form itself gets the focus when it opens: no keyboard jumps up on a phone, and Tab goes on from its beginning
    <div className="stack rq-form" style={gap(18)} tabIndex={-1} data-autofocus={autoFocus || undefined}>
      {x.kind === 'Leave' && (
        <div className="stack" style={gap(8)}>
          <div className="rq-leaves" role="group" aria-label="Kind of leave">
            {leave.map((l) => (
              <button key={l.id} type="button" className="rq-leave" aria-pressed={x.leaveTypeId === l.id} onClick={() => set({ leaveTypeId: l.id })}>
                <span>{l.name}</span>
                <small className="num">{l.left != null ? `${num(l.left)} left` : l.code}</small>
              </button>
            ))}
          </div>
          {err('leaveTypeId') && <ErrorLine>{err('leaveTypeId')}</ErrorLine>}
        </div>
      )}
      {dates}
      {x.kind === 'Leave' && (
        <Switch checked={x.halfDay} disabled={!x.firstDay || (x.lastDay != null && daysBetween(x.firstDay, x.lastDay) > 0)} onChange={(halfDay) => set({ halfDay })} label="Only half the day" hint="Possible when it is one day" />
      )}
      {x.kind === 'MissedPunch' && (
        <div className="stack" style={gap(12)}>
          {x.firstDay && <div className="rq-dayinfo">{day?.info}</div>}
          <div className="rq-times">
            <TimeField label="Time in" value={x.inAt} onChange={(inAt) => set({ inAt })} error={err('inAt')} optional />
            <div className="stack" style={gap(8)}>
              <TimeField label="Time out" value={x.outAt == null ? null : x.outAt % 1440} onChange={(m) => set({ outAt: m == null ? null : m + (x.outAt == null ? (day?.night && m < 840 ? 1440 : 0) : x.outAt >= 1440 ? 1440 : 0) })} error={err('outAt')} optional />
              <Checkbox checked={(x.outAt ?? 0) >= 1440} disabled={x.outAt == null} onChange={(on) => set({ outAt: ((x.outAt ?? 0) % 1440) + (on ? 1440 : 0) })}>
                On the next morning
              </Checkbox>
            </div>
          </div>
          <p className="faint sm">Fill in only what is missing.</p>
        </div>
      )}
      {x.kind === 'ShiftChange' && <SelectField label="Wanted shift" value={x.shiftId} onChange={(shiftId) => set({ shiftId })} placeholder="Choose a shift" error={err('shiftId')} options={(lists?.shifts ?? []).map((s) => ({ value: s.id, label: `${s.name}, ${shiftHours(s)}` }))} />}
      <Words label="Reason" value={x.reason ?? ''} onChange={(reason) => set({ reason })} options={REASONS[x.kind]} error={err('reason')} placeholder="In a few words" />
      {check}
    </div>
  )
}

const ErrorLine = ({ children }: { children: ReactNode }) => (
  <span className="err rq-err" role="alert">
    <Icon name="warning-circle" size={16} fill />
    {children}
  </span>
)

/** Asks the server while somebody fills the form in, and tells what the request would mean. */
export function useCheck(path: string, x: RequestInput | null, wrap: (x: RequestInput) => unknown = (x) => x) {
  const full = x && ready(x)
  return usePreview<RequestCheck>(path, full ? wrap(full) : null)
}

/** One quiet line at the end of the form. It has its room from the beginning, so the buttons never move. */
export function CheckLine({ check, kind, approve }: { check: ReturnType<typeof useCheck>; kind: RequestKind; approve?: boolean }) {
  const { data: d, error, busy } = check
  const parts: ReactNode[] = []
  if (d && (kind === 'Leave' || kind === 'Duty' || kind === 'ShiftChange')) parts.push(<b key="d">{days(d.days)}</b>)
  if (d?.daysOff) parts.push(<span key="o">{days(d.daysOff)} off in between not counted</span>)
  for (const b of d?.balances ?? [])
    if (b.after != null)
      parts.push(
        <span key={b.year}>
          {b.after < 0 ? `${days(-b.after)} more than there is` : `${days(b.after)} left after`}
          {d!.balances.length > 1 ? ` in ${b.yearName}` : ''}
        </span>,
      )
  return (
    <div className="rq-check" data-busy={busy || undefined} data-bad={!!error || undefined} aria-live="polite">
      {error ? (
        <span>{error.field && error.field !== 'employeeId' ? 'Look at the message above.' : error.message}</span>
      ) : d ? (
        <>
          <Icon name={approve ? 'check-circle' : 'paper-plane-tilt'} size={18} fill />
          <span>
            {parts.map((p, i) => (
              <span key={i}>
                {i > 0 && ' · '}
                {p}
              </span>
            ))}
            {parts.length > 0 && <br />}
            {d.notes.map((n) => (
              <span key={n}>{n} </span>
            ))}
            <span className="muted">{approve ? 'It counts at once' : d.waitsFor.length ? `Goes to ${names(d.waitsFor)}` : 'Goes to your HR office'}</span>
          </span>
        </>
      ) : (
        <span className="faint">You see here what the request means before it is sent.</span>
      )}
    </div>
  )
}

/** The punches of a day in one line, for the missed punch form. */
export function DayInfo({ shift, start, end, timed, punches }: { shift: string | null; start: number | null; end: number | null; timed: boolean; punches: string[] }) {
  return (
    <>
      <Icon name="clock" size={18} />
      <span>
        {shift && timed && start != null && end != null ? `Shift ${shift}, ${hhmm(start)} to ${hhmm(end)}. ` : ''}
        {punches.length ? `Known: ${punches.map((p) => p.slice(11, 16)).join(', ')}` : 'No punch is known for this day'}
      </span>
    </>
  )
}
