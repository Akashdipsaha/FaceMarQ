import { useState } from 'react'
import type { BlockInput, GroupInput, LeaveEffect, LeaveInput, LeavingReason, MoveEffect, PeopleChanged, RuleInput } from '@/api/people'
import { call, fieldError, useChoices, useSend } from '@/app/api'
import { addDays, showDay, today } from '@/lib/dates'
import { useQuery } from '@tanstack/react-query'
import { Button, Checkbox, Combobox, DateField, Dialog, Drawer, Icon, type IconName, Note, SelectField, Switch, TextArea, TextField } from '@/ui'
import { RuleForm } from './RuleForm'
import { itemOptions, newRule, options, people, reasons, unitOptions } from './words'

/** The people an action is for: one from the profile, or the ticked rows of the directory. */
export type Target = { ids: number[]; name?: string }
type Props = { target: Target; onClose: () => void; onDone?: () => void }
const who = (t: Target) => t.name ?? people(t.ids.length)

/** What an action answers, in the words of the button that did it. */
const said = (what: (n: string) => string) => (r: PeopleChanged) => `${what(people(r.people))}${r.skipped ? `. ${people(r.skipped)} did not need it` : ''}${r.taskId ? '. Their days are being worked out in the background' : ''}`

function useChange<T>(path: string, input: T, done: (r: PeopleChanged) => string, { onClose, onDone }: Props) {
  return useSend<void, PeopleChanged>(() => call('POST', path, input), { areas: ['people', 'tasks'], done, after: () => (onDone?.(), onClose()) })
}

const Effect = ({ icon, children }: { icon: IconName; children: React.ReactNode }) => (
  <li>
    <Icon name={icon} size={18} />
    <span>{children}</span>
  </li>
)

/* ---------------------------------------------------------------- transfer */

export function MoveDialog(p: Props) {
  const choices = useChoices()
  const [unitId, setUnit] = useState<number | null>(null)
  const [since, setSince] = useState<string | null>(today())
  const [note, setNote] = useState('')
  const input = { ids: p.target.ids, unitId, since, note }
  const effect = useQuery({ queryKey: ['people', 'move', p.target.ids, unitId], enabled: unitId != null, queryFn: () => call<MoveEffect>('POST', 'people/move/effect', input) }).data
  const send = useChange('people/move', input, said((n) => (p.target.name ? `${p.target.name} ${since && since > today() ? 'will move' : 'moved'}` : `${n} ${since && since > today() ? 'will move' : 'moved'}`)), p)
  const later = since != null && since > today()
  return (
    <Dialog open title={`Transfer ${who(p.target)}`} width={520} onClose={p.onClose} onSubmit={() => send.mutate()} footer={<Foot onClose={p.onClose} busy={send.isPending} action={later ? `Transfer on ${showDay(since, 'short')}` : 'Transfer'} />}>
      <div className="stack">
        <Combobox label="New unit" placeholder="Choose a unit" value={unitId} onChange={setUnit} options={unitOptions(choices?.units)} error={fieldError(send.error, 'unitId')} />
        <DateField label="First day there" value={since} onChange={setSince} max={addDays(today(), 366)} error={fieldError(send.error, 'since')} hint={later ? 'Until then nothing changes. The transfer happens by itself on this day.' : since && since < today() ? 'The days since then move to the new unit as well.' : undefined} />
        <TextField label="Note" optional value={note} onChange={setNote} error={fieldError(send.error, 'note')} />
        {effect && effect.moving > 0 && (
          <ul className="effects">
            <Effect icon="device-tablet">{effect.joins.length ? `Sent to ${effect.joins.join(', ')}` : 'The new unit has no terminal, so there is nowhere to punch yet'}</Effect>
            {effect.leaves.length > 0 && <Effect icon="minus-circle">Removed from {effect.leaves.join(', ')}</Effect>}
            {effect.withoutStoredFace > 0 && <Effect icon="user-focus">{effect.withoutStoredFace === 1 ? 'One face is' : `${effect.withoutStoredFace} faces are`} only on the old terminal. It is fetched first, and stays there until then</Effect>}
            <Effect icon="calendar-star">{effect.calendarChanges ? 'The holiday calendar of the new unit applies' : 'The holiday calendar stays the same'}</Effect>
            <Effect icon="clock">Shift and weekly offs stay as they are</Effect>
          </ul>
        )}
      </div>
    </Dialog>
  )
}

const Foot = ({ onClose, busy, action, danger, disabled }: { onClose: () => void; busy: boolean; action: string; danger?: boolean; disabled?: boolean }) => (
  <>
    <Button kind="quiet" onClick={onClose}>
      Cancel
    </Button>
    <Button kind={danger ? 'danger' : 'primary'} submit busy={busy} disabled={disabled}>
      {action}
    </Button>
  </>
)

/* --------------------------------------------- department, designation ... */

const fields = [
  { key: 'departmentId', label: 'Department', list: 'departments' },
  { key: 'designationId', label: 'Designation', list: 'designations' },
  { key: 'gradeId', label: 'Grade', list: 'grades' },
  { key: 'batchId', label: 'Batch', list: 'batches' },
  { key: 'categoryId', label: 'Category', list: 'categories' },
] as const

export function GroupDialog(p: Props) {
  const choices = useChoices()
  const [form, setForm] = useState<GroupInput>({ ids: p.target.ids, set: [], departmentId: null, designationId: null, gradeId: null, batchId: null, categoryId: null, mayPunchByPhone: true })
  const send = useChange('people/group', form, said((n) => `${n} changed`), p)
  const tick = (key: string, on: boolean) => setForm((f) => ({ ...f, set: on ? [...f.set, key] : f.set.filter((k) => k !== key) }))
  return (
    <Dialog open title={`Change ${who(p.target)}`} sub="Tick what should change. Everything else stays as it is." width={520} onClose={p.onClose} onSubmit={() => send.mutate()} footer={<Foot onClose={p.onClose} busy={send.isPending} action={`Change ${people(p.target.ids.length)}`} disabled={!form.set.length} />}>
      <div className="stack" style={{ gap: 10 }}>
        {fields.map((f) => {
          const on = form.set.includes(f.key)
          return (
            <div key={f.key} className="change-row">
              <Checkbox checked={on} onChange={(v) => tick(f.key, v)}>
                {f.label}
              </Checkbox>
              <Combobox aria-label={f.label} placeholder={on ? 'Clear the value' : 'Stays as it is'} clearable value={form[f.key]} onChange={(v) => setForm((x) => ({ ...x, [f.key]: v, set: x.set.includes(f.key) || v == null ? x.set : [...x.set, f.key] }))} options={itemOptions(choices?.[f.list])} error={fieldError(send.error, f.key)} />
            </div>
          )
        })}
        <div className="change-row">
          <Checkbox checked={form.set.includes('mayPunchByPhone')} onChange={(v) => tick('mayPunchByPhone', v)}>
            Phone punches
          </Checkbox>
          <SelectField aria-label="Phone punches" value={form.mayPunchByPhone ? 'yes' : 'no'} onChange={(v) => setForm((x) => ({ ...x, mayPunchByPhone: v === 'yes', set: x.set.includes('mayPunchByPhone') ? x.set : [...x.set, 'mayPunchByPhone'] }))} options={[{ value: 'yes', label: 'Allowed' }, { value: 'no', label: 'Not allowed' }]} />
        </div>
      </div>
    </Dialog>
  )
}

/* ------------------------------------------------------------ working rule */

export function RuleDrawer(p: Props) {
  const choices = useChoices()
  const [rule, setRule] = useState<RuleInput>({ ...newRule, since: today() })
  const [keepRest, setKeep] = useState(true)
  const send = useChange('people/rule', { ids: p.target.ids, rule, keepRest }, said((n) => `Working rule set for ${n}`), p)
  return (
    <Drawer open title={`Working rule for ${who(p.target)}`} sub="Earlier rules stay in the history of each person." width={600} dirty={rule.shiftId != null || rule.autoGroupId != null} onClose={p.onClose} onSubmit={() => send.mutate()} footer={<Foot onClose={p.onClose} busy={send.isPending} action={`Set for ${people(p.target.ids.length)}`} />}>
      <div className="stack" style={{ gap: 20 }}>
        <Switch label="Everybody keeps their own weekly offs" hint="Turn it off to give all of them the same days" checked={keepRest} onChange={setKeep} />
        <RuleForm value={rule} onChange={setRule} error={send.error} choices={choices} dated keepRest={keepRest} />
      </div>
    </Drawer>
  )
}

/* ------------------------------------------------------------------- block */

export function BlockDialog(p: Props & { now?: { from: string | null; until: string | null; reason: string | null } }) {
  const [form, setForm] = useState<BlockInput>({ ids: p.target.ids, from: p.now?.from ?? today(), until: p.now?.until ?? null, reason: p.now?.reason ?? '' })
  const send = useChange('people/block', form, said((n) => `${p.target.name ?? n} blocked`), p)
  return (
    <Dialog open title={`Block ${who(p.target)}`} width={500} onClose={p.onClose} onSubmit={() => send.mutate()} footer={<Foot danger onClose={p.onClose} busy={send.isPending} action="Block" />}>
      <div className="stack">
        <p className="muted">Punches between these days are not counted. They wait on the exceptions list, where they can still be accepted.</p>
        <div className="fields">
          <DateField label="From" value={form.from} onChange={(from) => setForm({ ...form, from })} error={fieldError(send.error, 'from')} />
          <DateField label="Until and including" optional hint="Empty: until someone unblocks" value={form.until} onChange={(until) => setForm({ ...form, until })} error={fieldError(send.error, 'until')} />
        </div>
        <TextArea label="Reason" rows={3} value={form.reason ?? ''} onChange={(reason) => setForm({ ...form, reason })} error={fieldError(send.error, 'reason')} />
      </div>
    </Dialog>
  )
}

/* ------------------------------------------------- leaving and coming back */

export function LeaveDialog(p: Props) {
  const [form, setForm] = useState<LeaveInput>({ ids: p.target.ids, lastDay: today(), reason: null, note: '' })
  const effect = useQuery({ queryKey: ['people', 'leave', p.target.ids, form.lastDay], enabled: form.lastDay != null, queryFn: () => call<LeaveEffect>('POST', 'people/leave/effect', form) }).data
  const send = useChange('people/leave', form, said((n) => `${p.target.name ?? n} marked as left`), p)
  const later = form.lastDay != null && form.lastDay >= today()
  return (
    <Dialog open title={`Mark ${who(p.target)} as left`} width={520} onClose={p.onClose} onSubmit={() => send.mutate()} footer={<Foot danger onClose={p.onClose} busy={send.isPending} action="Mark as left" />}>
      <div className="stack">
        <div className="fields">
          <DateField label="Last day" hint="Still a working day" value={form.lastDay} onChange={(lastDay) => setForm({ ...form, lastDay })} max={addDays(today(), 366)} error={fieldError(send.error, 'lastDay')} />
          <SelectField<LeavingReason> label="Reason" value={form.reason} onChange={(reason) => setForm({ ...form, reason })} options={options(reasons)} error={fieldError(send.error, 'reason')} />
        </div>
        <TextArea label="Note" optional rows={2} value={form.note ?? ''} onChange={(note) => setForm({ ...form, note })} error={fieldError(send.error, 'note')} />
        {effect && (
          <ul className="effects">
            <Effect icon="clock-counter-clockwise">All attendance stays, and they can be taken back</Effect>
            {effect.terminals > 0 && <Effect icon="device-tablet">{later ? 'After the last day, removed' : 'Removed'} from {effect.terminals === 1 ? 'the terminal' : `terminals in ${effect.terminals} places`}</Effect>}
            {effect.accounts > 0 && <Effect icon="user-circle-minus">{effect.accounts === 1 ? 'The user account is' : `${effect.accounts} user accounts are`} disabled{later ? ' after the last day' : ''}</Effect>}
            {effect.requests > 0 && <Effect icon="clipboard-text">{effect.requests === 1 ? 'One waiting request is' : `${effect.requests} waiting requests are`} withdrawn</Effect>}
            {effect.roster > 0 && <Effect icon="calendar-x">The roster after this day is cleared</Effect>}
          </ul>
        )}
        {!!effect?.punchesAfter && <Note tone="late">There {effect.punchesAfter === 1 ? 'is one punch' : `are ${effect.punchesAfter} punches`} after this day. Check that the date is right.</Note>}
      </div>
    </Dialog>
  )
}

export function ReturnDialog({ leftOn, ...p }: Props & { leftOn?: string | null }) {
  const [on, setOn] = useState<string | null>(today())
  const send = useChange('people/return', { ids: p.target.ids, on }, said((n) => `${p.target.name ?? n} taken back`), p)
  return (
    <Dialog open title={`Take ${who(p.target)} back`} width={480} onClose={p.onClose} onSubmit={() => send.mutate()} footer={<Foot onClose={p.onClose} busy={send.isPending} action="Take back" />}>
      <div className="stack">
        <DateField label="First day back" value={on} onChange={setOn} min={leftOn ?? undefined} max={today()} error={fieldError(send.error, 'on')} hint={leftOn ? `The last day was ${showDay(leftOn)}. If they never really left, choose the day after it.` : undefined} />
        <ul className="effects">
          <Effect icon="clock">The working rule and unit from before apply again</Effect>
          <Effect icon="device-tablet">They are sent to the terminals of their unit again</Effect>
          <Effect icon="user-circle">A disabled user account stays disabled until it is switched on under Users</Effect>
        </ul>
      </div>
    </Dialog>
  )
}
