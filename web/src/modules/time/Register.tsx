import { useEffect, useRef, useState, useSyncExternalStore } from 'react'
import type { RegisterPage, RegisterRow, RegisterState } from '@/api/time'
import { file, refresh, url } from '@/app/api'
import { useListChoices } from '@/app/focus'
import { useLive } from '@/app/live'
import { useSession } from '@/app/session'
import { showDay, today } from '@/lib/dates'
import { Button, Combobox, BulkBar, DayStepper, Dot, Empty, Icon, Note, Page, Panel, Person, Pill, type Sort, Table, type Tone, count } from '@/ui'
import { BulkFix } from './BulkFix.tsx'
import { DayDrawer } from './DayDrawer.tsx'
import { Clock, ClosedNote, DayLine, FilterBar, hours, Hours, LineScale, rangeOf, stateOf, useAddress, usePages, usePeopleFilters } from './parts.tsx'

// the ones that are always there come first, so none of them moves when the numbers arrive
const STATES: { value: RegisterState; label: string; tone?: Tone; always?: boolean; today?: string }[] = [
  { value: 'All', label: 'Everybody', always: true },
  { value: 'Present', label: 'Present', tone: 'ok', always: true, today: 'Came' },
  { value: 'Absent', label: 'Absent', tone: 'absent', always: true, today: 'Not in yet' },
  { value: 'Due', label: 'Due later', tone: 'away' },
  { value: 'NoData', label: 'No data', tone: 'miss' },
  { value: 'Untracked', label: 'Not tracked', tone: 'half' },
  { value: 'Late', label: 'Late', tone: 'late', always: true },
  { value: 'SinglePunch', label: 'One punch', tone: 'miss', always: true },
  { value: 'AtWork', label: 'At work', tone: 'ok' },
  { value: 'LeftEarly', label: 'Left early', tone: 'late' },
  { value: 'Overtime', label: 'Overtime', tone: 'brand' },
  { value: 'DayOff', label: 'Day off', tone: 'away' },
  { value: 'OnLeave', label: 'Leave or duty', tone: 'leave' },
  { value: 'Corrected', label: 'Corrected', tone: 'brand' },
]

const ROOM = matchMedia('(min-width: 1540px)')
const watchRoom = (f: () => void) => {
  ROOM.addEventListener('change', f)
  return () => ROOM.removeEventListener('change', f)
}

export default function Register() {
  const me = useSession()
  const a = useAddress()
  const lists = useListChoices()
  const people = usePeopleFilters()
  const date = a.get('date') ?? today()
  const now = date === today()
  const state = STATES.find((s) => s.value === a.get('state'))?.value ?? 'All'
  const sort: Sort = { key: a.get('sort') ?? 'name', desc: a.get('desc') === 'true' }
  const query = { date, ...people, shift: a.ids('shift'), state, sort: sort.key, desc: sort.desc }
  const list = usePages<RegisterPage>('time/register', query, 100, now ? 60_000 : undefined)
  const rows = list.rows as RegisterRow[] | undefined
  const counts = new Map(list.first?.counts.map((c) => [c.state, c.count]))
  const [open, setOpen] = useState<{ id: number; date: string } | null>(null)
  const [picked, setPicked] = useState<Set<string | number>>(new Set())
  const [fixing, setFixing] = useState(false)
  const range = list.first?.hours ?? rangeOf([])
  const manyUnits = (lists?.units.length ?? 2) > 1
  // where there is no room for a column of its own, the unit stands below the name
  const roomy = useSyncExternalStore(watchRoom, () => ROOM.matches)

  useEffect(() => setPicked(new Set()), [date, state])
  // many people arrive within seconds, so the list follows once they have
  const timer = useRef(0)
  useLive('punch', () => {
    if (!now || timer.current) return
    timer.current = window.setTimeout(() => {
      timer.current = 0
      void refresh('time')
    }, 2500)
  })
  useEffect(() => () => window.clearTimeout(timer.current), [])

  return (
    <Page
      wide
      title="Daily register"
      lead={now ? 'Everybody expected today. The list follows the terminals by itself.' : 'Who came, when, and what it counts as. Open a line to see why, or to correct it.'}
      actions={
        <>
          <DayStepper value={date} onChange={(d) => a.set({ date: d === today() ? null : d })} />
          <Button icon="file-xls" href={url('time/register/export', query)}>
            Excel
          </Button>
        </>
      }
    >
      <FilterBar>
        <div style={{ width: 160 }}>
          <Combobox multiple size="sm" aria-label="All shifts" allLabel="All shifts" noun="shifts" options={(lists?.shifts ?? []).map((s) => ({ value: s.id, label: s.code, hint: s.name }))} value={a.ids('shift')} onChange={(v) => a.set({ shift: v })} />
        </div>
      </FilterBar>
      <div className="time-states no-print" role="group" aria-label="Show">
        {STATES.filter((s) => s.always || s.value === state || (counts.get(s.value) ?? 0) > 0).map((s) => (
          <button key={s.value} type="button" aria-pressed={s.value === state} onClick={() => a.set({ state: s.value === 'All' || s.value === state ? null : s.value })}>
            <b className="num">{list.first ? count(counts.get(s.value)) : '–'}</b>
            <span>
              {s.tone && <Dot tone={now && s.value === 'Absent' ? 'away' : s.tone} />}
              {(now && s.today) || s.label}
            </span>
          </button>
        ))}
      </div>
      <ClosedNote units={list.first?.closedFor ?? []} />
      {list.error && !rows ? (
        <Note tone="absent" action={<Button size="sm" onClick={list.again}>Try again</Button>}>
          {list.error.message}
        </Note>
      ) : (
        <Panel flush>
          <Table
            rows={rows}
            loading={list.loading}
            stale={list.stale}
            rowKey={(r) => r.employeeId}
            onRow={(r) => setOpen({ id: r.employeeId, date })}
            onEnd={list.more}
            sort={sort}
            onSort={(s) => a.set({ sort: s.key, desc: s.desc ? 'true' : null })}
            selected={me.can('time.correct') ? picked : undefined}
            onSelect={me.can('time.correct') ? setPicked : undefined}
            height="max(calc(100dvh - 312px), var(--time-list))"
            caption={`Attendance on ${showDay(date)}`}
            columns={[
              { key: 'name', head: 'Person', phone: 'title', pin: true, sortBy: () => 0, cell: (r) => <div className="time-reg-name"><Person name={r.name} sub={[r.empNo, manyUnits && !roomy ? r.unit : r.department].filter(Boolean).join(' · ')} src={file(r.photoId)} /></div> },
              manyUnits && roomy && { key: 'unit', head: 'Unit', phone: 'hide', width: 98, sortBy: () => 0, cell: (r) => <span className="nowrap">{r.unit}</span> },
              { key: 'shift', head: 'Shift', phone: 'hide', width: 74, sortBy: () => 0, cell: (r) => (r.day.isRest && !r.day.punches.length ? <span className="faint">–</span> : (r.day.shift ?? <span className="faint">–</span>)) },
              { key: 'line', width: 172, head: rows ? <LineScale {...range} /> : '', label: 'Timeline', phone: 'hide', cell: (r) => <DayLine compact day={r.day} range={range} /> },
              { key: 'in', head: 'In', align: 'right', width: 66, sortBy: () => 0, cell: (r) => <Clock day={date} at={r.day.firstIn} /> },
              { key: 'out', head: 'Out', align: 'right', width: 72, sortBy: () => 0, cell: (r) => <Clock day={date} at={r.day.punches.length > 1 ? r.day.lastPunch : null} /> },
              { key: 'work', head: 'Worked', align: 'right', width: 88, sortBy: () => 0, cell: (r) => <Hours of={r.day.workMinutes} /> },
              { key: 'late', head: 'Late', align: 'right', width: 68, phone: 'hide', sortBy: () => 0, cell: (r) => <Minutes of={r.day.lateMinutes} excused={r.day.excused} /> },
              { key: 'early', head: 'Early', align: 'right', width: 74, phone: 'hide', sortBy: () => 0, cell: (r) => <Minutes of={r.day.earlyMinutes} excused={r.day.excused} /> },
              { key: 'overtime', head: 'Overtime', align: 'right', width: 100, phone: 'hide', sortBy: () => 0, cell: (r) => <Hours of={r.day.overtimeMinutes} /> },
              { key: 'symbol', head: 'Result', width: 166, phone: 'end', sortBy: () => 0, cell: (r) => <Result row={r} /> },
            ]}
            empty={
              <Empty icon="calendar-blank" title={state === 'All' ? 'Nobody to show' : 'Nobody in this group'} action={state !== 'All' && <Button onClick={() => a.set({ state: null })}>Show everybody</Button>}>
                {state === 'All' ? 'No person fits these filters on this day.' : 'On this day nobody fits it with these filters.'}
              </Empty>
            }
          />
        </Panel>
      )}
      <BulkBar selected={picked} noun={picked.size === 1 ? 'person' : 'people'} onClear={() => setPicked(new Set())}>
        <Button kind="quiet" size="sm" icon="clock-clockwise" onClick={() => setFixing(true)}>
          Add missing punches
        </Button>
      </BulkBar>
      {fixing && (
        <BulkFix
          days={[...picked].map((id) => ({ employeeId: Number(id), date }))}
          onClose={() => setFixing(false)}
          onDone={() => {
            setFixing(false)
            setPicked(new Set())
          }}
        />
      )}
      {open && <DayDrawer id={open.id} date={open.date} onDate={(d) => setOpen({ ...open, date: d })} onClose={() => setOpen(null)} />}
    </Page>
  )
}

const Minutes = ({ of, excused }: { of: number; excused: boolean }) =>
  of ? (
    <span className={excused ? 'num faint nowrap' : 'num nowrap'} title={excused ? 'Excused' : undefined}>
      {hours(of)}
    </span>
  ) : (
    <span className="faint">–</span>
  )

export function Result({ row }: { row: RegisterRow }) {
  const s = stateOf(row.day)
  return (
    <span className="row nowrap" style={{ gap: 6 }}>
      <Pill tone={s.tone}>{s.text}</Pill>
      {row.day.corrected && <Icon name="pencil-simple" size={15} label="Corrected by hand" className="ico faint" />}
    </span>
  )
}
