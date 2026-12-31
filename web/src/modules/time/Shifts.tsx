import { useEffect, useRef, useState } from 'react'
import type { AutoGroupInput, AutoGroupRow, AutoTestResult, OvertimeSetup, SetupSaved, ShiftInput, ShiftRow, SlabRow, WindowRow } from '@/api/time'
import { call, fieldError, useApi, useSend } from '@/app/api'
import { useSession } from '@/app/session'
import { Button, Checkbox, Dialog, Drawer, Empty, hhmm, IconButton, Note, NumberField, Page, Panel, Pill, SelectField, Skeleton, Switch, Table, Tabs, Tag, TextField, TimeField, confirm } from '@/ui'
import { hours, peopleWord, RecalcDialog, type RecalcFor, span, useAddress, usePreview } from './parts.tsx'

type Tab = 'shifts' | 'auto' | 'overtime'

export default function Shifts() {
  const a = useAddress()
  const tab = (['shifts', 'auto', 'overtime'] as const).find((t) => t === a.get('tab')) ?? 'shifts'
  const [recalc, setRecalc] = useState<RecalcFor | null>(null)
  const shifts = useApi<ShiftRow[]>('time/shifts')
  return (
    <Page title="Shifts" lead="When work begins and ends, how a shift is found by the first punch, and what counts as overtime.">
      <Tabs<Tab>
        label="Shifts"
        value={tab}
        onChange={(t) => a.set({ tab: t === 'shifts' ? null : t })}
        tabs={[
          { value: 'shifts', label: 'Shifts', icon: 'clock' },
          { value: 'auto', label: 'Automatic shifts', icon: 'flow-arrow' },
          { value: 'overtime', label: 'Overtime', icon: 'timer' },
        ]}
      />
      {shifts.error ? <Note tone="absent">{shifts.error.message}</Note> : tab === 'shifts' ? <ShiftList rows={shifts.data} onChanged={setRecalc} /> : tab === 'auto' ? <Groups shifts={shifts.data ?? []} onChanged={setRecalc} /> : <Slabs onChanged={setRecalc} />}
      {recalc && <RecalcDialog about={recalc} onClose={() => setRecalc(null)} />}
    </Page>
  )
}

/* ------------------------------------------------------------------------ shifts */

const long = (s: { startsAt: number; endsAt: number }) => (s.endsAt <= s.startsAt ? s.endsAt + 1440 : s.endsAt) - s.startsAt
const HOURS = [0, 6, 12, 18, 24]

/** A shift on the clock of one day. A night shift goes on at the left. */
function ShiftBar({ s, scale }: { s: { startsAt: number; endsAt: number; lateAfter: number | null }; scale?: boolean }) {
  const pct = (m: number) => `${(m / 1440) * 100}%`
  const parts = s.endsAt > s.startsAt ? [[s.startsAt, s.endsAt]] : [[s.startsAt, 1440], [0, s.endsAt]]
  const grace = (s.lateAfter ?? s.startsAt) - s.startsAt
  return (
    <span className="time-hours-bar">
      <span className="time-hours-track" role="img" aria-label={`${hhmm(s.startsAt)} to ${hhmm(s.endsAt)}`}>
        {parts.map(([f, t]) => (
          <span key={f} className="time-hours-work" style={{ left: pct(f!), width: pct(t! - f!) }} />
        ))}
        {grace > 0 && <span className="time-hours-grace" title={`${span(grace)} of grace`} style={{ left: pct(s.startsAt), width: pct(grace) }} />}
      </span>
      {scale && <HourScale />}
    </span>
  )
}
const HourScale = () => (
  <span className="time-hours-scale num" aria-hidden>
    {HOURS.map((h) => (
      <span key={h} style={{ left: `${(h / 24) * 100}%` }}>
        {String(h).padStart(2, '0')}
      </span>
    ))}
  </span>
)

function ShiftList({ rows, onChanged }: { rows?: ShiftRow[]; onChanged: (r: RecalcFor) => void }) {
  const [edit, setEdit] = useState<ShiftRow | 'new' | null>(null)
  const [archived, setArchived] = useState(false)
  const old = rows?.filter((r) => r.archived).length ?? 0
  return (
    <>
      <Panel
        flush
        title="Shifts"
        actions={
          <>
            {old > 0 && (
              <Checkbox checked={archived} onChange={setArchived}>
                Show {old} archived
              </Checkbox>
            )}
            <Button kind="primary" size="sm" icon="plus" onClick={() => setEdit('new')}>
              Add a shift
            </Button>
          </>
        }
      >
        <Table
          rows={rows?.filter((r) => archived || !r.archived)}
          loading={!rows}
          rowKey={(r) => r.id}
          onRow={setEdit}
          columns={[
            { key: 'code', head: 'Code', width: 70, phone: 'end', cell: (r) => <Tag>{r.code}</Tag> },
            {
              key: 'name',
              head: 'Name',
              phone: 'title',
              width: 200,
              cell: (r) => (
                <span className="row" style={{ gap: 8 }}>
                  {r.name}
                  {r.archived && <Pill>Archived</Pill>}
                </span>
              ),
            },
            { key: 'time', head: 'Time', width: 190, cell: (r) => (r.earlyBefore == null ? <span className="muted">No fixed times</span> : <span className="num nowrap">{hhmm(r.startsAt)} – {hhmm(r.endsAt)} <span className="faint">{hours(long(r))} h</span></span>) },
            { key: 'bar', head: <HourScale />, label: 'Day', phone: 'hide', cell: (r) => r.earlyBefore != null && <ShiftBar s={r} /> },
            { key: 'grace', head: 'Grace', width: 90, align: 'right', cell: (r) => (r.lateAfter != null && r.lateAfter > r.startsAt ? span(r.lateAfter - r.startsAt) : <span className="faint">–</span>) },
            { key: 'people', head: 'People', width: 190, cell: (r) => <span className="muted">{[r.people ? peopleWord(r.people) : null, r.groups.length ? r.groups.join(', ') : null].filter(Boolean).join(', ') || 'Not used'}</span> },
          ]}
          empty={
            <Empty icon="clock" title="No shifts yet" action={<Button kind="primary" onClick={() => setEdit('new')}>Add a shift</Button>}>
              A shift says when work begins and ends, so that late, early and overtime can be found.
            </Empty>
          }
        />
      </Panel>
      {edit && <ShiftForm shift={edit === 'new' ? null : edit} onClose={() => setEdit(null)} onChanged={onChanged} />}
    </>
  )
}

function ShiftForm({ shift, onClose, onChanged }: { shift: ShiftRow | null; onClose: () => void; onChanged: (r: RecalcFor) => void }) {
  const first: ShiftInput = shift
    ? { code: shift.code, name: shift.name, timed: shift.earlyBefore != null, startsAt: shift.startsAt, endsAt: shift.endsAt, lateAfter: shift.lateAfter, lateFrom: shift.lateFrom, earlyBefore: shift.earlyBefore, archived: shift.archived }
    : { code: '', name: '', timed: true, startsAt: 540, endsAt: 1080, lateAfter: 550, lateFrom: 540, earlyBefore: 1080, archived: false }
  const [v, setV] = useState(first)
  const [fromGrace, setFromGrace] = useState(first.lateFrom != null && first.lateFrom !== first.startsAt)
  const set = (x: Partial<ShiftInput>) => setV({ ...v, ...x })
  const dirty = JSON.stringify(v) !== JSON.stringify(first) || fromGrace !== (first.lateFrom != null && first.lateFrom !== first.startsAt)
  const grace = v.startsAt != null && v.lateAfter != null ? v.lateAfter - v.startsAt : 0
  const body = { ...v, lateFrom: fromGrace ? v.lateAfter : v.startsAt }
  const save = useSend((b: ShiftInput) => call<SetupSaved>(shift ? 'PUT' : 'POST', shift ? `time/shifts/${shift.id}` : 'time/shifts', b), {
    areas: ['time', 'choices'],
    done: 'Shift saved',
    after: (r) => {
      onClose()
      if (r.recalculate) onChanged({ shiftId: r.id, what: `The times of shift ${v.code} have changed.` })
    },
  })
  const err = (f: string) => fieldError(save.error, f)
  const night = v.startsAt != null && v.endsAt != null && v.endsAt <= v.startsAt
  // an earlier limit is fine, a later one marks people early who stayed to the end
  const odd = v.timed && v.earlyBefore != null && v.endsAt != null && v.startsAt != null && ((v.earlyBefore - v.startsAt + 1440) % 1440) > ((v.endsAt - v.startsAt + 1440) % 1440)
  return (
    <Drawer
      open
      onClose={onClose}
      dirty={dirty}
      title={shift ? `Shift ${shift.code}` : 'New shift'}
      sub={shift && (shift.people || shift.groups.length ? `Used by ${[shift.people ? peopleWord(shift.people) : null, ...shift.groups].filter(Boolean).join(', ')}` : 'Not used yet')}
      onSubmit={() => save.mutate(body)}
      footer={
        <>
          {shift && (
            <Button kind="quiet" busy={save.isPending && save.variables.archived !== shift.archived} onClick={() => save.mutate({ ...first, archived: !shift.archived })}>
              {shift.archived ? 'Bring back' : 'Archive'}
            </Button>
          )}
          <span className="grow" />
          <Button kind="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button kind="primary" submit busy={save.isPending}>
            Save shift
          </Button>
        </>
      }
    >
      <div className="stack">
        <div className="fields">
          <TextField label="Code" value={v.code ?? ''} onChange={(code) => set({ code })} maxLength={20} error={err('code')} hint="Short, for rosters and reports" autoFocus={!shift} />
          <TextField label="Name" value={v.name ?? ''} onChange={(name) => set({ name })} maxLength={100} error={err('name')} />
        </div>
        <Switch checked={v.timed} onChange={(timed) => set({ timed })} label="Fixed times" hint="Off for flexible work: hours are added up, nothing is late or early." />
        {v.timed && (
          <>
            {v.startsAt != null && v.endsAt != null && <ShiftBar s={{ startsAt: v.startsAt, endsAt: v.endsAt, lateAfter: v.lateAfter }} scale />}
            <div className="fields">
              <TimeField label="Starts" value={v.startsAt} onChange={(m) => set({ startsAt: m, lateAfter: m == null ? null : Math.min(1439, m + Math.max(0, grace)) })} error={err('startsAt')} />
              <TimeField label="Ends" value={v.endsAt} onChange={(m) => set({ endsAt: m, earlyBefore: v.earlyBefore === v.endsAt ? m : v.earlyBefore })} error={err('endsAt')} hint={night ? 'On the next morning' : undefined} />
              <TimeField label="In time until" value={v.lateAfter} onChange={(m) => set({ lateAfter: m })} error={err('lateAfter')} hint={grace > 0 ? `${span(grace)} of grace` : 'No grace'} />
              <TimeField label="Early when leaving before" value={v.earlyBefore} onChange={(m) => set({ earlyBefore: m })} error={err('earlyBefore')} />
            </div>
            {grace > 0 && (
              <Checkbox checked={fromGrace} onChange={setFromGrace}>
                Count late minutes from {hhmm(v.lateAfter!)}, not from {hhmm(v.startsAt!)}
              </Checkbox>
            )}
            {err('lateFrom') && <Note tone="absent">{err('lateFrom')}</Note>}
            {odd && <Note tone="late">Leaving counts as early until {hhmm(v.earlyBefore!)}, which is after the shift ends at {hhmm(v.endsAt!)}. People who stay to the end would be marked as leaving early.</Note>}
          </>
        )}
        {err('archived') && <Note tone="absent">{err('archived')}</Note>}
      </div>
    </Drawer>
  )
}

/* ------------------------------------------------------------- automatic shifts */

const HUES = ['var(--series-1)', 'var(--series-2)', 'var(--series-3)', 'var(--series-5)', 'var(--series-4)', 'var(--series-6)']
const SNAP = 15

type EditorProps = { windows: WindowRow[]; shifts: ShiftRow[]; order: number[]; onChange?: (w: WindowRow[]) => void; at?: number | null }

/** The day as a line, divided by which shift a first punch gives. Joints can be dragged, or moved with the arrow keys. */
function WindowBar({ windows, shifts, order, onChange, at }: EditorProps) {
  const track = useRef<HTMLSpanElement>(null)
  const drag = useRef<{ from?: number; to?: number } | null>(null)
  const list = [...windows].sort((x, y) => x.from - y.from)
  const pct = (m: number) => `${(m / 1440) * 100}%`
  // where one window ends and the next begins, both move together
  const joints: { at: number; ends?: number; starts?: number }[] = []
  list.forEach((w, i) => {
    if (i === 0 ? w.from > 0 : list[i - 1]!.to + 1 !== w.from) joints.push({ at: w.from, starts: i })
    if (i < list.length - 1 && list[i + 1]!.from === w.to + 1) joints.push({ at: w.to + 1, ends: i, starts: i + 1 })
    else if (w.to < 1439) joints.push({ at: w.to + 1, ends: i })
  })
  const move = (j: { ends?: number; starts?: number }, to: number) => {
    const low = j.ends != null ? list[j.ends]!.from + SNAP : j.starts! > 0 ? list[j.starts! - 1]!.to + 1 : 0
    const high = j.starts != null ? list[j.starts]!.to + 1 - SNAP : j.ends! < list.length - 1 ? list[j.ends! + 1]!.from : 1440
    const m = Math.max(low, Math.min(high, to))
    onChange?.(list.map((w, i) => (i === j.ends && i === j.starts ? w : i === j.ends ? { ...w, to: m - 1 } : i === j.starts ? { ...w, from: m } : w)))
  }
  return (
    <span className="time-hours-bar">
      <span
        ref={track}
        className="time-windows"
        onPointerMove={(e) => {
          if (!drag.current || !track.current) return
          const box = track.current.getBoundingClientRect()
          move(drag.current as { ends?: number; starts?: number }, Math.round((((e.clientX - box.left) / box.width) * 1440) / SNAP) * SNAP)
        }}
        onPointerUp={() => (drag.current = null)}
        onPointerCancel={() => (drag.current = null)}
      >
        {list.map((w) => {
          const s = shifts.find((x) => x.id === w.shiftId)
          return (
            <span key={w.from} className="time-window" title={`${hhmm(w.from)} to ${hhmm(w.to)}: shift ${s?.code ?? '?'}`} style={{ left: pct(w.from), width: pct(w.to + 1 - w.from), '--hue': HUES[Math.max(0, order.indexOf(w.shiftId)) % HUES.length] } as React.CSSProperties}>
              {s?.code ?? '?'}
            </span>
          )
        })}
        {onChange &&
          joints.map((j, i) => (
            <button
              key={i}
              type="button"
              className="time-joint"
              style={{ left: pct(j.at) }}
              role="slider"
              aria-label="Change of shift"
              aria-valuemin={0}
              aria-valuemax={1440}
              aria-valuenow={j.at}
              aria-valuetext={hhmm(j.at)}
              title={hhmm(j.at)}
              onPointerDown={(e) => {
                drag.current = j as never
                track.current?.setPointerCapture(e.pointerId)
              }}
              onKeyDown={(e) => {
                const step = e.key === 'ArrowLeft' ? -SNAP : e.key === 'ArrowRight' ? SNAP : 0
                if (!step) return
                e.preventDefault()
                move(j, j.at + step)
              }}
            />
          ))}
        {at != null && <span className="time-window-now" style={{ left: pct(at) }} />}
      </span>
      <HourScale />
    </span>
  )
}

/** Each shift gets the time around its start, up to half way to its neighbours. */
function windowsFor(shifts: ShiftRow[]): WindowRow[] {
  const s = [...shifts].sort((a, b) => a.startsAt - b.startsAt).filter((x, i, l) => !i || l[i - 1]!.startsAt !== x.startsAt)
  if (!s.length) return []
  if (s.length === 1) return [{ from: 0, to: 1439, shiftId: s[0]!.id }]
  const borders = s.map((x, i) => {
    const next = s[(i + 1) % s.length]!
    const gap = (next.startsAt - x.startsAt + 1440) % 1440
    return Math.round((x.startsAt + gap / 2) / SNAP) * SNAP
  })
  const out: WindowRow[] = []
  s.forEach((x, i) => {
    const from = borders[(i + s.length - 1) % s.length]! % 1440
    const to = borders[i]! % 1440
    if (from < to) out.push({ from, to: to - 1, shiftId: x.id })
    else {
      out.push({ from, to: 1439, shiftId: x.id })
      if (to > 0) out.push({ from: 0, to: to - 1, shiftId: x.id })
    }
  })
  return out.sort((a, b) => a.from - b.from)
}

function Groups({ shifts, onChanged }: { shifts: ShiftRow[]; onChanged: (r: RecalcFor) => void }) {
  const { data, error } = useApi<AutoGroupRow[]>('time/auto-groups')
  const [edit, setEdit] = useState<AutoGroupRow | 'new' | null>(null)
  if (error) return <Note tone="absent">{error.message}</Note>
  return (
    <>
      <div className="row between wrap">
        <p className="muted grow" style={{ maxWidth: 640 }}>
          People with automatic shifts need no roster. The time of their first punch tells which shift they work that day.
        </p>
        <Button kind="primary" size="sm" icon="plus" onClick={() => setEdit('new')}>
          Add a group
        </Button>
      </div>
      {!data ? (
        <Skeleton h={160} r={12} />
      ) : !data.length ? (
        <Empty icon="flow-arrow" title="No automatic groups yet">
          Make one when people change shifts often and nobody wants to write a roster.
        </Empty>
      ) : (
        data.map((g) => {
          const order = [...new Set(g.windows.map((w) => w.shiftId))]
          return (
            <Panel
              key={g.id}
              title={g.name}
              sub={g.people ? peopleWord(g.people) : 'Nobody uses it yet'}
              actions={
                <Button size="sm" onClick={() => setEdit(g)}>
                  Edit
                </Button>
              }
            >
              <WindowBar windows={g.windows} shifts={shifts} order={order} />
            </Panel>
          )
        })
      )}
      {edit && <GroupForm group={edit === 'new' ? null : edit} shifts={shifts} onClose={() => setEdit(null)} onChanged={onChanged} />}
    </>
  )
}

function GroupForm({ group, shifts, onClose, onChanged }: { group: AutoGroupRow | null; shifts: ShiftRow[]; onClose: () => void; onChanged: (r: RecalcFor) => void }) {
  const timed = shifts.filter((s) => s.earlyBefore != null && !s.archived)
  const [first] = useState<AutoGroupInput>(() => (group ? { name: group.name, defaultShiftId: group.defaultShiftId, windows: group.windows, outLimits: group.outLimits } : { name: '', defaultShiftId: timed[0]?.id ?? 0, windows: windowsFor(timed.slice(0, 3)), outLimits: [] }))
  const [v, setV] = useState(first)
  const [build, setBuild] = useState<Set<number> | null>(null)
  const [at, setAt] = useState<number | null>(820)
  const windows = [...v.windows].sort((x, y) => x.from - y.from)
  const used = [...new Set([...windows.map((w) => w.shiftId), v.defaultShiftId])].filter(Boolean)
  const limit = (id: number) => v.outLimits.find((o) => o.shiftId === id)?.minutes ?? 240
  const name = (id: number | null | undefined) => {
    const s = shifts.find((x) => x.id === id)
    return s ? `${s.code}, ${s.name}` : 'no shift'
  }
  const options = timed.map((s) => ({ value: String(s.id), label: `${s.code}, ${s.name}`, hint: `${hhmm(s.startsAt)} to ${hhmm(s.endsAt)}` }))
  const body: AutoGroupInput = { ...v, windows, outLimits: used.map((id) => ({ shiftId: id, minutes: limit(id) })) }
  const test = usePreview<AutoTestResult>('time/auto-groups/test', at == null || !v.defaultShiftId ? null : { at, defaultShiftId: v.defaultShiftId, windows, outLimits: body.outLimits })
  const save = useSend(() => call<SetupSaved>(group ? 'PUT' : 'POST', group ? `time/auto-groups/${group.id}` : 'time/auto-groups', body), {
    areas: ['time', 'choices'],
    done: 'Group saved',
    after: (r) => {
      onClose()
      if (r.recalculate && group?.people) onChanged({ autoGroupId: r.id, what: `The windows of ${v.name} have changed.` })
    },
  })
  const drop = useSend(() => call('DELETE', `time/auto-groups/${group!.id}`), { areas: ['time', 'choices'], done: 'Group deleted', after: onClose })
  const set = (i: number, x: Partial<WindowRow>) => setV({ ...v, windows: windows.map((w, j) => (j === i ? { ...w, ...x } : w)) })
  const add = () => {
    // into the first free stretch, or the second half of the longest window
    let free: [number, number] | null = null
    let at = 0
    for (const w of windows) {
      if (w.from - at >= SNAP) {
        free = [at, w.from - 1]
        break
      }
      at = w.to + 1
    }
    if (!free && 1440 - at >= SNAP) free = [at, 1439]
    const shiftId = timed.find((s) => !used.includes(s.id))?.id ?? timed[0]?.id
    if (!shiftId) return
    if (free) return setV({ ...v, windows: [...windows, { from: free[0], to: free[1], shiftId }] })
    const long = windows.reduce((a, b) => (b.to - b.from > a.to - a.from ? b : a))
    const half = Math.round((long.from + long.to) / 2 / SNAP) * SNAP
    setV({ ...v, windows: [...windows.map((w) => (w === long ? { ...w, to: half - 1 } : w)), { from: half, to: long.to, shiftId }] })
  }
  const r = test.last
  return (
    <Drawer
      open
      onClose={onClose}
      width={760}
      dirty={JSON.stringify(v) !== JSON.stringify(first)}
      title={group ? group.name : 'New automatic group'}
      sub="The first punch of a day falls into one of these windows and gets its shift."
      onSubmit={() => save.mutate()}
      footer={
        <>
          {group && (
            <Button kind="danger-quiet" busy={drop.isPending} onClick={async () => (await confirm({ title: `Delete ${group.name}?`, body: 'The shifts themselves stay.', action: 'Delete group', danger: true })) && drop.mutate()}>
              Delete
            </Button>
          )}
          <span className="grow" />
          <Button kind="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button kind="primary" submit busy={save.isPending}>
            Save group
          </Button>
        </>
      }
    >
      <div className="stack" style={{ '--gap': '22px' } as React.CSSProperties}>
        <div className="fields">
          <TextField label="Name" value={v.name ?? ''} onChange={(n) => setV({ ...v, name: n })} error={fieldError(save.error, 'name')} autoFocus={!group} />
          <SelectField label="Usual shift" hint="For days without a punch" value={String(v.defaultShiftId || '')} options={options} onChange={(s) => setV({ ...v, defaultShiftId: Number(s) })} error={fieldError(save.error, 'defaultShiftId')} />
        </div>
        <section className="stack">
          <div className="row between wrap">
            <h3>Windows</h3>
            <div className="row" style={{ gap: 6 }}>
              <Button size="sm" kind="quiet" icon="sparkle" onClick={() => setBuild(new Set(used))}>
                Build from shifts
              </Button>
              <Button size="sm" kind="quiet" icon="plus" onClick={add}>
                Add a window
              </Button>
            </div>
          </div>
          <WindowBar windows={windows} shifts={shifts} order={used} at={at} onChange={(w) => setV({ ...v, windows: w })} />
          {fieldError(save.error, 'windows') && <Note tone="absent">{fieldError(save.error, 'windows')}</Note>}
          <ul className="time-window-list">
            {windows.map((w, i) => (
              <li key={i}>
                <span className="time-swatch" style={{ background: HUES[Math.max(0, used.indexOf(w.shiftId)) % HUES.length] }} />
                <TimeField size="sm" aria-label="First punch from" value={w.from} onChange={(m) => m != null && set(i, { from: m })} />
                <span className="muted">to</span>
                <TimeField size="sm" aria-label="First punch to" value={w.to} onChange={(m) => m != null && set(i, { to: m })} />
                <span className="grow">
                  <SelectField size="sm" aria-label="Shift" value={String(w.shiftId)} options={options} onChange={(s) => set(i, { shiftId: Number(s) })} />
                </span>
                <IconButton icon="x" size="sm" label="Remove this window" disabled={windows.length === 1} onClick={() => setV({ ...v, windows: windows.filter((_, j) => j !== i) })} />
              </li>
            ))}
          </ul>
          <p className="sm faint">A punch outside every window gets the shift whose start is nearest.</p>
        </section>
        <section className="stack time-tester">
          <div className="row wrap" style={{ gap: 10 }}>
            <b>What would a first punch at</b>
            <div style={{ width: 110 }}>
              <TimeField size="sm" aria-label="Time to try" value={at} onChange={setAt} />
            </div>
            <b>give?</b>
          </div>
          <p aria-live="polite">
            {test.error ? test.error.message : !r ? 'Enter a time.' : (
              <>
                Shift <b>{name(r.shiftId)}</b>
                {r.dayBefore ? ', counted for the day before' : ''}
                {r.lateMinutes ? `, ${span(r.lateMinutes)} late` : ', in time'}. {r.outUntil != null && `Punches until ${hhmm(r.outUntil)} belong to the same day; after that a new one begins.`}
                {!r.inWindow && ' No window holds this time, so the nearest start decided.'}
              </>
            )}
          </p>
        </section>
        <section className="stack">
          <h3>How long after the end somebody may still punch out</h3>
          <p className="sm muted">Within this time a punch is the way out of the shift. Later it begins the next one.</p>
          {used.map((id) => (
            <div key={id} className="row between">
              <span>{name(id)}</span>
              <div className="row" style={{ gap: 8, width: 150 }}>
                <NumberField size="sm" aria-label={`Hours after shift ${name(id)}`} suffix="hours" value={limit(id) / 60} onChange={(h) => setV({ ...v, outLimits: [...v.outLimits.filter((o) => o.shiftId !== id), { shiftId: id, minutes: Math.round((h ?? 0) * 60) }] })} />
              </div>
            </div>
          ))}
          {fieldError(save.error, 'outLimits') && <Note tone="absent">{fieldError(save.error, 'outLimits')}</Note>}
        </section>
      </div>
      {build && (
        <Dialog
          open
          title="Build windows from shifts"
          sub="Each shift gets the time around its start. You can move the borders afterwards."
          onClose={() => setBuild(null)}
          onSubmit={() => {
            const chosen = timed.filter((s) => build.has(s.id))
            setV({ ...v, windows: windowsFor(chosen), defaultShiftId: build.has(v.defaultShiftId) ? v.defaultShiftId : (chosen[0]?.id ?? 0) })
            setBuild(null)
          }}
          footer={
            <Button kind="primary" submit disabled={!build.size}>
              Build windows
            </Button>
          }
        >
          <div className="stack" style={{ '--gap': '10px' } as React.CSSProperties}>
            {timed.map((s) => (
              <Checkbox
                key={s.id}
                checked={build.has(s.id)}
                onChange={(on) => {
                  const n = new Set(build)
                  on ? n.add(s.id) : n.delete(s.id)
                  setBuild(n)
                }}
              >
                {s.code}, {s.name}, {hhmm(s.startsAt)} to {hhmm(s.endsAt)}
              </Checkbox>
            ))}
          </div>
        </Dialog>
      )}
    </Drawer>
  )
}

/* ------------------------------------------------------------------------ overtime */

const BASIS = { ByHoursMode: 'Hours worked beyond the length of the shift', AfterShift: 'Time after the end of the shift', BeforeAndAfter: 'Time before the start and after the end of the shift' }

function Slabs({ onChanged }: { onChanged: (r: RecalcFor) => void }) {
  const me = useSession()
  const { data, error } = useApi<OvertimeSetup>('time/overtime-slabs')
  const [rows, setRows] = useState<{ from: number | null; to: number | null; counts: number | null }[] | null>(null)
  const [tried, setTried] = useState<number | null>(50)
  const list = rows ?? data?.slabs ?? []
  const save = useSend((s: SlabRow[]) => call<SetupSaved>('PUT', 'time/overtime-slabs', s), {
    areas: ['time'],
    done: 'Overtime slabs saved',
    after: (r) => {
      setRows(null)
      if (r.recalculate) onChanged({ what: 'The overtime slabs have changed.' })
    },
  })
  useEffect(() => setRows(null), [data])
  if (error) return <Note tone="absent">{error.message}</Note>
  if (!data) return <Skeleton h={240} r={12} />
  const ready = list.every((r) => r.from != null && r.to != null && r.counts != null)
  const hit = tried == null ? null : list.find((r) => r.from != null && r.to != null && tried >= r.from && tried <= r.to)
  const counted = tried == null ? 0 : tried < data.minimum ? 0 : list.length ? (hit?.counts ?? 0) : tried
  const set = (i: number, x: Partial<(typeof list)[number]>) => setRows(list.map((r, j) => (j === i ? { ...r, ...x } : r)))
  return (
    <div className="split">
      <Panel
        title="Slabs"
        sub="Turns the minutes somebody stayed into the minutes that count. Without slabs every minute counts."
        actions={
          <Button size="sm" icon="plus" onClick={() => setRows([...list, { from: list.length ? (list.at(-1)!.to ?? 0) + 1 : 30, to: null, counts: null }])}>
            Add a slab
          </Button>
        }
        foot={
          rows && (
            <div className="row" style={{ gap: 8, justifyContent: 'flex-end' }}>
              <Button kind="quiet" onClick={() => setRows(null)}>
                Undo
              </Button>
              <Button kind="primary" busy={save.isPending} disabled={!ready} onClick={() => save.mutate(list as SlabRow[])}>
                Save slabs
              </Button>
            </div>
          )
        }
      >
        {!list.length ? (
          <Empty icon="timer" title="Every minute counts">
            Add slabs to round overtime, for example 30 to 59 minutes count as 30.
          </Empty>
        ) : (
          <table className="time-slabs">
            <thead>
              <tr>
                <th>From</th>
                <th>To</th>
                <th>Counts as</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {list.map((r, i) => (
                <tr key={i}>
                  <td>
                    <NumberField size="sm" aria-label="From minutes" suffix="min" value={r.from} onChange={(from) => set(i, { from })} />
                  </td>
                  <td>
                    <NumberField size="sm" aria-label="To minutes" suffix="min" value={r.to} onChange={(to) => set(i, { to })} />
                  </td>
                  <td>
                    <NumberField size="sm" aria-label="Counts as minutes" suffix="min" value={r.counts} onChange={(counts) => set(i, { counts })} />
                  </td>
                  <td>
                    <IconButton icon="x" size="sm" label="Remove this slab" onClick={() => setRows(list.filter((_, j) => j !== i))} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {save.error?.field === 'slabs' && <Note tone="absent">{save.error.message}</Note>}
      </Panel>
      <div className="stack">
        <Panel title="Try it">
          <div className="stack">
            <NumberField label="Somebody stayed" suffix="minutes" value={tried} onChange={setTried} />
            <p>
              <b className="num">{span(counted)}</b> {counted === 1 ? 'counts' : 'count'} as overtime.
              {!!list.length && !hit && tried != null && tried >= data.minimum && <span className="muted"> No slab holds this time, so nothing counts.</span>}
            </p>
          </div>
        </Panel>
        <Panel title="What is measured">
          <p>{BASIS[data.basis]}.</p>
          <p className="muted">{data.minimum ? `Less than ${span(data.minimum)} does not count.` : 'There is no minimum.'}</p>
          {me.can('setup.manage') && <p className="sm faint">Both are changed in the settings of attendance.</p>}
        </Panel>
      </div>
    </div>
  )
}
