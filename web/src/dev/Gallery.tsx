import { useState } from 'react'
import * as U from '../ui/index.ts'

/** Every shared component on one page, with made-up data. Open /_gallery in development. */
const bump = (at: number, size: number, width: number) => (i: number) => size * Math.exp(-(((i - at) / width) ** 2))
const arrive = [bump(22.5, 212, 1.1), bump(24, 260, 0.9), bump(34.6, 64, 1.5), bump(37, 90, 1), bump(54, 96, 1)]
const leave = [bump(24.8, 120, 0.9), bump(56.4, 60, 1), bump(48, 24, 3)]
const quarter = (fs: ((i: number) => number)[], until: number) => Array.from({ length: 96 }, (_, i) => (i < until ? Math.round(fs.reduce((a, f) => a + f(i), 0)) : 0))

type P = { id: number; name: string; emp: string; unit: string; dept: string; inAt: string; late: number; state: 'ok' | 'late' | 'absent' | 'leave' }
const NAMES = ['Asha Verma', 'Biren Kalita', 'Chandan Rao', 'Dipa Nath', 'Elias Tudu', 'Farida Khatun', 'Gopal Shaw', 'Hema Pillai', 'Imran Ali', 'Jyoti Das', 'Kiran Oraon', 'Latika Bose']
const PEOPLE: P[] = NAMES.map((name, i) => ({ id: i + 1, name, emp: `W${1020 + i * 7}`, unit: ['North Mill', 'River Mill', 'Head Office'][i % 3]!, dept: ['Spinning', 'Weaving', 'Batching', 'Finishing'][i % 4]!, inAt: `0${5 + (i % 2)}:${50 - i * 3 < 10 ? '0' : ''}${Math.max(2, 50 - i * 3)}`, late: i % 5 === 2 ? 12 + i : 0, state: (['ok', 'ok', 'late', 'absent', 'ok', 'leave'] as const)[i % 6]! }))
const LABEL = { ok: 'Present', late: 'Late', absent: 'Absent', leave: 'On leave' }

export function Gallery() {
  const [seg, setSeg] = useState('day')
  const [tab, setTab] = useState('people')
  const [name, setName] = useState('')
  const [unit, setUnit] = useState<string | null>('a')
  const [units, setUnits] = useState<string[]>(['a'])
  const [on, setOn] = useState(true)
  const [t, setT] = useState<number | null>(360)
  const [sel, setSel] = useState<Set<string | number>>(new Set())
  const [drawer, setDrawer] = useState(false)
  const [date, setDate] = useState<string | null>('2026-12-27')
  const [step, setStep] = useState('2026-12-26')
  const [month, setMonth] = useState('2026-12')
  const [range, setRange] = useState<U.Range>({ from: '2026-12-08', to: '2026-12-19' })
  const days = Array.from({ length: 30 }, (_, i) => ({ label: String(i + 1), full: `${i + 1} December`, values: [980 + Math.round(120 * Math.sin(i / 3)), 60 + ((i * 13) % 40), i % 7 === 6 ? 20 : 90 + ((i * 7) % 50)] }))
  const opts = [
    { value: 'a', label: 'North Mill', hint: 'NM' },
    { value: 'b', label: 'River Mill', hint: 'RM', depth: 1 },
    { value: 'c', label: 'Head Office', hint: 'HO' },
  ]
  return (
    <U.Page title="Component gallery" lead="Made-up data, only for checking how the pieces look and behave." actions={<><U.Button icon="export">Export</U.Button><U.Button kind="primary" icon="plus" onClick={() => setDrawer(true)}>Add someone</U.Button></>}>
      <U.DayFlow
        now={14 * 60 + 12}
        arrivals={quarter(arrive, 57)}
        departures={quarter(leave, 57)}
        due={quarter([bump(88, 180, 0.7)], 96)}
        shifts={[
          { code: 'A', start: 360, end: 840, expected: 640, present: 588 },
          { code: 'General', start: 540, end: 1050, expected: 210, present: 201 },
          { code: 'B', start: 840, end: 1320, expected: 590, present: 402 },
          { code: 'C', start: 1320, end: 1800, expected: 410, present: 0 },
        ]}
        headline={{ value: 1204, label: 'inside now', detail: 'of 1,480 expected by this time' }}
        side={
          <U.FlowFigures items={([['Present', 1191, 'ok'], ['Late', 84, 'late'], ['Absent', 122, 'absent'], ['On leave', 21, 'leave'], ['Day off', 60, 'away']] as const).map(([label, value, tone]) => ({ label, value, mark: <U.Dot tone={tone} />, onClick: () => undefined }))} />
        }
      />
      <div className="grid" style={{ '--min': '210px' } as React.CSSProperties}>
        {([['On time today', 1107, 'ok', 'check-circle', '93% of those present'], ['Came late', 84, 'late', 'clock-countdown', '14 min on average'], ['Did not come', 122, 'absent', 'x-circle', '18 more than yesterday'], ['Terminals online', '4 of 16', 'brand', 'device-tablet', '11 silent for a day']] as const).map(([l, v, tone, icon, d]) => (
          <U.Panel key={l}><U.Stat label={l} value={v} tone={tone} icon={icon} detail={d} /></U.Panel>
        ))}
      </div>
      <div className="split">
        <U.Panel title="Attendance this month" sub="People per day">
          <U.Columns label="Attendance this month" stacked data={days} series={[{ name: 'Present', color: 'var(--series-1)' }, { name: 'Late', color: 'var(--series-2)' }, { name: 'Absent', color: 'var(--series-3)' }]} />
        </U.Panel>
        <U.Panel title="Most absent" sub="Share of the roster, last 7 days">
          <U.BarList format={(n) => `${n}%`} rows={[{ key: 1, label: 'Spinning', value: 14 }, { key: 2, label: 'Weaving', value: 11 }, { key: 3, label: 'Batching', value: 9 }, { key: 4, label: 'Finishing', value: 4 }, { key: 5, label: 'Power house', value: 2 }]} />
        </U.Panel>
      </div>
      <div className="split">
        <U.Panel title="Late arrivals" sub="Per cent of those present">
          <U.Lines label="Late arrivals" format={(n) => `${n}%`} data={days.map((d, i) => ({ ...d, values: [8 + 3 * Math.sin(i / 4), 5 + 2 * Math.cos(i / 5)].map((v) => +v.toFixed(1)) }))} series={[{ name: 'North Mill', color: 'var(--series-1)' }, { name: 'River Mill', color: 'var(--series-2)' }]} />
        </U.Panel>
        <U.Panel title="When people arrive">
          <U.HeatGrid label="Arrivals by weekday and hour" noun="arrivals" rows={['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun']} cols={Array.from({ length: 24 }, (_, h) => String(h))} values={Array.from({ length: 7 }, (_, d) => Array.from({ length: 24 }, (_, h) => Math.round((h === 5 || h === 13 || h === 21 ? 200 : h === 9 ? 80 : 6) * (d === 6 ? 0.2 : 1))))} />
        </U.Panel>
      </div>
      <U.Tabs label="Sections" value={tab} onChange={setTab} tabs={[{ value: 'people', label: 'People', icon: 'users', count: 733 }, { value: 'time', label: 'Time', icon: 'clock' }, { value: 'files', label: 'Files' }]} />
      <div className="filters">
        <U.Segmented label="View" value={seg} onChange={setSeg} options={[{ value: 'day', label: 'Day' }, { value: 'week', label: 'Week' }, { value: 'month', label: 'Month', count: 31 }]} />
        <U.Search value={name} onChange={setName} placeholder="Name or number" />
        <U.DayStepper value={step} onChange={setStep} />
        <U.MonthStepper value={month} onChange={setMonth} />
        <U.RangeField value={range} onChange={setRange} />
        <span className="spacer" />
        <U.Menu trigger={<U.IconButton icon="dots-three" label="More" />} items={[{ label: 'Export to Excel', icon: 'file-xls', onSelect: () => U.toast.ok('Exported 733 people') }, { separator: true }, { label: 'Remove', icon: 'trash', danger: true, onSelect: () => void U.confirm({ title: 'Remove 3 people?', body: 'Their attendance stays.', action: 'Remove 3 people', danger: true }) }]} />
      </div>
      <U.Panel flush>
        <U.Table
          rows={PEOPLE}
          rowKey={(r) => r.id}
          onRow={() => setDrawer(true)}
          selected={sel}
          onSelect={setSel}
          columns={[
            { key: 'name', head: 'Name', phone: 'title', sortBy: (r) => r.name, cell: (r) => <U.Person name={r.name} sub={r.emp} /> },
            { key: 'unit', head: 'Unit', sortBy: (r) => r.unit, cell: (r) => r.unit },
            { key: 'dept', head: 'Department', cell: (r) => r.dept },
            { key: 'day', head: 'Today', width: 220, phone: 'hide', cell: (r) => <U.DayStrip compact from={300} to={1000} shift={{ from: 360, to: 840 }} spans={r.state === 'ok' || r.state === 'late' ? [{ from: 360 + r.late, to: 840, kind: 'work' }] : []} punches={r.state === 'ok' ? [{ at: 352, dir: 'in' }, { at: 842, dir: 'out' }] : []} /> },
            { key: 'in', head: 'In', align: 'right', sortBy: (r) => r.inAt, cell: (r) => (r.state === 'ok' || r.state === 'late' ? r.inAt : '–') },
            { key: 'state', head: 'Status', phone: 'hide', cell: (r) => <U.Pill tone={r.state} icon={r.state === 'ok' ? 'check-circle' : r.state === 'late' ? 'clock-countdown' : r.state === 'absent' ? 'x-circle' : 'suitcase-rolling'}>{r.late ? `${r.late} min late` : LABEL[r.state]}</U.Pill> },
          ]}
        />
      </U.Panel>
      <U.BulkBar selected={sel} noun="people" onClear={() => setSel(new Set())}>
        <U.Button kind="quiet" size="sm" icon="device-tablet">Send to terminals</U.Button>
        <U.Button kind="danger-quiet" size="sm" icon="trash">Remove</U.Button>
      </U.BulkBar>
      <U.Panel title="Form">
        <div className="fields">
          <U.TextField label="Full name" value={name} onChange={setName} placeholder="As on the ID card" />
          <U.TextField label="Mobile" value="" onChange={() => undefined} optional hint="Used for alerts only" icon="phone" />
          <U.TextField label="Employee number" value="W1020" onChange={() => undefined} error="Another person already has this number" />
          <U.Combobox label="Unit" options={opts} value={unit} onChange={setUnit} icon="factory" clearable />
          <U.Combobox label="Units" multiple noun="units" options={opts} value={units} onChange={setUnits} />
          <U.SelectField label="Shift type" value="fixed" onChange={() => undefined} options={[{ value: 'fixed', label: 'Fixed' }, { value: 'flexi', label: 'Flexible' }]} />
          <U.TimeField label="Shift starts" value={t} onChange={setT} />
          <U.DateField label="From" value={date} onChange={setDate} />
          <U.Switch label="Notify the supervisor" hint="Sends one message per day" checked={on} onChange={setOn} />
        </div>
      </U.Panel>
      <div className="grid">
        <U.Note>Terminals keep working when the network is down. Records arrive when it is back.</U.Note>
        <U.Note tone="late">11 terminals have been silent for more than a day.</U.Note>
        <U.Note tone="absent">The connection to the mail server was refused.</U.Note>
      </div>
      <U.Panel><U.Empty icon="user-focus" title="No faces waiting" action={<U.Button kind="tint" icon="camera">Take a photo</U.Button>}>New photos appear here when someone enrols at a terminal or on a phone.</U.Empty></U.Panel>
      <U.Drawer open={drawer} onClose={() => setDrawer(false)} title="Add someone" sub="They can use every terminal of their unit straight away." footer={<><U.Button kind="quiet" onClick={() => setDrawer(false)}>Cancel</U.Button><U.Button kind="primary" onClick={() => (setDrawer(false), U.toast.ok('Asha Verma added', { label: 'Undo', onClick: () => undefined }))}>Add person</U.Button></>}>
        <div className="stack">
          <U.DayStrip from={300} to={1140} now={852} shift={{ from: 360, to: 840, label: 'A' }} spans={[{ from: 360, to: 372, kind: 'late' }, { from: 372, to: 600, kind: 'work' }, { from: 600, to: 630, kind: 'break' }, { from: 630, to: 840, kind: 'work' }, { from: 840, to: 960, kind: 'ot' }]} punches={[{ at: 372, dir: 'in' }, { at: 600, dir: 'out' }, { at: 630, dir: 'in' }, { at: 960, dir: 'out', manual: true }]} />
          <U.DefList rows={[['Unit', 'North Mill'], ['Department', 'Spinning'], ['Shift', 'A, 06:00 to 14:00'], ['Card', '']]} />
        </div>
      </U.Drawer>
    </U.Page>
  )
}
