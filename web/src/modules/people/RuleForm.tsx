import type { RuleInput } from '@/api/people'
import type { Choices } from '@/api/platform'
import { type ApiError, fieldError } from '@/app/api'
import { addDays, addMonths, eachDay, firstOf, lastOf, monthOf, showDay, showMonth, today, weekday } from '@/lib/dates'
import { Combobox, DateField, Icon, Note, Segmented, SelectField, Switch, hhmm } from '@/ui'
import { hours, isRest, itemOptions, options, restSet, ruleWords, weekdays, weeks } from './words'

type Props = { value: RuleInput; onChange: (r: RuleInput) => void; error?: ApiError | null; choices?: Choices; /** Leave out when the date is asked for elsewhere. */ dated?: boolean; /** Everybody keeps their own weekly offs. */ keepRest?: boolean }

/** Everything that decides how a person's days are worked out, with the result in words on top. */
export function RuleForm({ value: r, onChange, error, choices, dated, keepRest }: Props) {
  const set = (patch: Partial<RuleInput>) => onChange({ ...r, ...patch })
  const words = keepRest ? `${ruleWords({ ...r, rest: '' }, choices).replace(/, no weekly off$/, '')}, weekly offs as they are` : ruleWords(r, choices)
  return (
    <div className="stack rule-form" style={{ gap: 20 }}>
      <div className="rule-preview" aria-live="polite">
        <Icon name="calendar-check" size={20} />
        <div>
          <b>{words}</b>
          <span>
            {[r.lateApplies ? 'Late arrival is counted' : 'Late arrival is not counted', r.overtimeApplies ? 'overtime is counted' : 'no overtime'].join(', ')}
            {dated && r.since ? `. From ${showDay(r.since)}${r.since > today() ? ' on' : r.since < today() ? ', so the days since then are worked out again' : ''}` : ''}.
          </span>
        </div>
      </div>

      {dated && <DateField label="First day" hint="The rule applies until a later one begins. Closed months do not change." value={r.since} onChange={(since) => set({ since })} max={addDays(today(), 366)} error={fieldError(error, 'since')} />}

      <fieldset className="stack" style={{ gap: 12 }}>
        <legend className="legend-title">Shift</legend>
        <Segmented
          label="How the shift is found"
          value={r.mode}
          onChange={(mode) => set({ mode })}
          options={[
            { value: 'Fixed', label: 'Fixed' },
            { value: 'Auto', label: 'Automatic' },
            { value: 'Flexible', label: 'Flexible' },
          ]}
        />
        {r.mode === 'Fixed' && (
          <Combobox label="Shift" hint="The same every day, unless the roster says otherwise" placeholder="Choose a shift" value={r.shiftId} onChange={(shiftId) => set({ shiftId })} error={fieldError(error, 'shiftId')} options={(choices?.shifts ?? []).map((s) => ({ value: s.id, label: `${s.name} (${s.code})`, hint: s.timed ? `${hhmm(s.startsAt)} to ${hhmm(s.endsAt)}` : 'No fixed times' }))} />
        )}
        {r.mode === 'Auto' && <Combobox label="Group of shifts" hint="The first punch of the day decides which shift it is" placeholder="Choose a group" value={r.autoGroupId} onChange={(autoGroupId) => set({ autoGroupId })} error={fieldError(error, 'autoGroupId')} options={itemOptions(choices?.autoGroups)} />}
        {r.mode === 'Flexible' && <p className="muted sm">No shift. Only the hours between the punches count, and nobody is late or early.</p>}
      </fieldset>

      {!keepRest && (
        <fieldset className="stack" style={{ gap: 12 }}>
          <legend className="legend-title">Weekly offs</legend>
          <RestEditor value={r.rest ?? ''} onChange={(rest) => set({ rest })} />
          {fieldError(error, 'rest') && <Note tone="absent">{fieldError(error, 'rest')}</Note>}
        </fieldset>
      )}

      <fieldset className="stack" style={{ gap: 14 }}>
        <legend className="legend-title">Counting</legend>
        <div className="fields">
          <SelectField label="Working hours are" hint={hours[r.hours].help} value={r.hours} onChange={(h) => set({ hours: h })} options={options({ FirstInToLastOut: hours.FirstInToLastOut.label, EveryPair: hours.EveryPair.label, FirstToLastPunch: hours.FirstToLastPunch.label })} />
          <Combobox label="Holiday calendar" hint="Empty means the calendar of the unit" placeholder="As the unit" clearable value={r.holidayGroupId} onChange={(holidayGroupId) => set({ holidayGroupId })} error={fieldError(error, 'holidayGroupId')} options={itemOptions(choices?.holidayGroups)} />
        </div>
        <Switch label="Count late arrival and early exit" hint="Off for people whose times are not fixed" checked={r.lateApplies} onChange={(lateApplies) => set({ lateApplies })} />
        <Switch label="Count overtime" checked={r.overtimeApplies} onChange={(overtimeApplies) => set({ overtimeApplies })} />
        <Switch label="One punch is enough" hint="Present with a single punch, for people who only sign in" checked={r.onePunchIsEnough} onChange={(onePunchIsEnough) => set({ onePunchIsEnough })} />
        <Switch label="Time before the shift counts as work" hint="Otherwise work starts with the shift" checked={r.earlyArrivalCounts} onChange={(earlyArrivalCounts) => set({ earlyArrivalCounts })} />
      </fieldset>
    </div>
  )
}

function RestEditor({ value, onChange }: { value: string; onChange: (text: string) => void }) {
  const set = restSet(value)
  const flip = (part: string, day: number) => {
    const next = new Set(set)
    if (next.has(part)) next.delete(part)
    else {
      next.add(part)
      // off every week includes the single weeks
      if (!part.includes(':')) for (const p of [...next]) if (p.endsWith(`:${day}`)) next.delete(p)
    }
    onChange([...next].join(';'))
  }
  const month = monthOf(today())
  return (
    <>
      <div className="rest" role="group" aria-label="Weekly offs">
        <span />
        {weekdays.map((d) => (
          <span key={d} className="rest-day" aria-hidden>
            {d.slice(0, 2)}
          </span>
        ))}
        <span className="rest-week">Every week</span>
        {weekdays.map((d, i) => (
          <button key={d} type="button" aria-pressed={set.has(String(i + 1))} aria-label={`Every ${d}`} onClick={() => flip(String(i + 1), i + 1)} />
        ))}
        {weeks.map((w) => [
          <span key={w.key} className="rest-week">
            {w.key === 'L' ? 'Last' : `${w.label} week`}
          </span>,
          ...weekdays.map((d, i) => {
            const every = set.has(String(i + 1))
            return <button key={`${w.key}${d}`} type="button" data-every={every || undefined} disabled={every} aria-pressed={every || set.has(`${w.key}:${i + 1}`)} aria-label={`${w.label} ${d}`} onClick={() => flip(`${w.key}:${i + 1}`, i + 1)} />
          }),
        ])}
      </div>
      <div className="rest-months">
        <RestMonth month={month} rest={value} />
        <RestMonth month={addMonths(month, 1)} rest={value} />
      </div>
      <p className="faint sm">A week is one row of the calendar, starting on Monday, as in SmartFace. The marked dates are the days off.</p>
    </>
  )
}

function RestMonth({ month, rest }: { month: string; rest: string }) {
  const first = firstOf(month)
  const days = eachDay(first, lastOf(month))
  const off = days.filter((d) => isRest(rest, d))
  return (
    <div className="rest-month" role="img" aria-label={`${showMonth(month)}: off on ${off.map((d) => Number(d.slice(8))).join(', ') || 'no day'}`}>
      <b>{showMonth(month)}</b>
      <div>
        {days.map((d, i) => (
          <span key={d} data-off={off.includes(d) || undefined} style={i ? undefined : { gridColumnStart: weekday(first) || 7 }}>
            {Number(d.slice(8))}
          </span>
        ))}
      </div>
    </div>
  )
}
