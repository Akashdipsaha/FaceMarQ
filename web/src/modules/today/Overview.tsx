import type { ReactNode } from 'react'
import { Link, useNavigate } from 'react-router'
import type { DayBoard, DayCourse, EndingDocuments, Group, GroupPerson, InsideNow, LatePerson, Occasion, PlaceTally, TerminalWatch, Todo, TodoKind, TrendDay } from '@/api/today'
import { file, url, useApi } from '@/app/api'
import { useLive } from '@/app/live'
import { useSession } from '@/app/session'
import { addDays, daysBetween, showDay, today } from '@/lib/dates'
import { Button, DayFlow, DayStepper, Drawer, Empty, FlowFigures, Icon, type IconName, Lines, Note, Num, Page, Panel, Person, Pill, Segmented, Skeleton, SplitBar, Table, Tooltip, count } from '@/ui'
import { GROUPS, UnitFilter, brief, people, percent, reload, time, useAddress, useNow, usePages, useThrottled, when } from './parts.tsx'

const LATE = 8
const EMPTY = Array<number>(96).fill(0)

export default function Overview() {
  const a = useAddress()
  const me = useSession()
  const go = useNavigate()
  const now = useNow()
  const asked = a.get('date')
  const date = asked && /^\d{4}-\d\d-\d\d$/.test(asked) && asked < today() ? asked : null
  const q = { date, unit: a.units }
  const every = date ? undefined : 60_000
  const board = useApi<DayBoard>('today/day', q, { every })
  const course = useApi<DayCourse>('today/course', q, { every })
  const trend = useApi<TrendDay[]>('today/trend', q)
  const late = useApi<LatePerson[]>('today/late', { ...q, take: LATE }, { every })
  const again = useThrottled(() => reload('day', 'course', 'late', 'inside'), 5000)
  useLive('punch', () => !date && again())
  useLive('terminal', () => !date && reload('terminals'))

  const t = board.data?.total
  const show = GROUPS.find((g) => g.group === a.get('show'))
  const register = (state?: string, extra: Record<string, string | number> = {}) => url('time', { date, unit: a.units, state, ...extra }).slice(4)
  const open = me.can('time.view') ? (state: string) => () => go(register(state)) : () => undefined
  const failed = board.error ?? course.error

  if (failed && !board.data)
    return (
      <Page title="Overview">
        <Filters date={date} />
        <Note tone="absent" action={<Button size="sm" onClick={() => (void board.refetch(), void course.refetch())}>Try again</Button>}>
          {failed.message}
        </Note>
      </Page>
    )
  const expected = t ? t.present + t.absent + t.due + t.noData : null
  return (
    <Page
      title="Overview"
      lead={
        <span className="td-asof">
          {showDay(date ?? today(), 'long')}
          <span className="faint"> {date ? 'as it stands now' : failed ? `Not updated since ${time(board.data?.asOf)}` : board.data ? `as of ${time(board.data.asOf)}` : ''}</span>
        </span>
      }
      actions={<Filters date={date} />}
    >
      <DayFlow
        now={date ? null : now}
        arrivals={course.data?.arrivals ?? EMPTY}
        departures={course.data?.departures ?? EMPTY}
        due={course.data?.due}
        shifts={course.data?.shifts.map((s) => ({ code: s.code, start: s.startsAt, end: s.endsAt, expected: s.expected, present: s.present })) ?? []}
        headline={{ value: t?.present, label: date ? 'were present' : 'present today', detail: t ? (t.rate == null ? `${people(expected!)} expected` : `of ${count(expected)} expected, attendance ${percent(t.rate)}`) : 'Loading' }}
        side={
          <FlowFigures
            items={[
              ...(date ? [] : [{ label: 'At work', value: t?.atWork, onClick: open('AtWork') }]),
              { label: 'Late', value: t?.late, onClick: open('Late') },
              { label: 'Left early', value: t?.leftEarly, onClick: open('LeftEarly') },
              { label: 'One punch', value: t?.onePunch, onClick: open('SinglePunch') },
              { label: 'Absent', value: t?.absent, onClick: () => a.set({ show: 'Absent' }) },
            ]}
          />
        }
      />
      <section className="panel td-groups" aria-label="Everybody, counted once">
        <SplitBar height={10} parts={GROUPS.map((g) => ({ tone: g.tone, value: t?.[g.key] ?? 0, label: g.label }))} />
        <div className="td-group-list">
          {GROUPS.map((g) => (
            <Tooltip key={g.group} text={g.help}>
              <button type="button" className="td-group" data-tone={g.tone} data-none={!t?.[g.key] || undefined} onClick={() => a.set({ show: g.group })}>
                <i aria-hidden />
                <b className="num">
                  <Num value={t?.[g.key]} />
                </b>
                <span>{g.label}</span>
              </button>
            </Tooltip>
          ))}
        </div>
      </section>

      <div className="split td-board">
        <div className="stack td-col">
          <Places board={board.data} register={me.can('time.view') ? register : null} />
          <Trend days={trend.data} pick={(d) => a.set({ date: d === today() ? null : d })} />
          <div className="td-duo">
            <Late rows={late.data} total={t?.late} all={me.can('time.view') ? register('Late') : null} past={!!date} />
            {!date && me.can('people.view') && <Occasions unit={a.units} />}
          </div>
        </div>
        <div className="stack td-col">
          {!date && <Todos unit={a.units} />}
          {!date && <Inside unit={a.units} />}
          {!date && me.can('terminals.view') && <Terminals unit={a.units} />}
          {!date && me.can('people.view') && <Documents unit={a.units} />}
        </div>
      </div>
      {show && <Who key={show.group} info={show} date={date} units={a.units} total={t?.[show.key]} register={me.can('time.view') ? register(show.group === 'Absent' || show.group === 'Present' ? show.group : show.group === 'Away' ? 'OnLeave' : show.group === 'Rest' || show.group === 'Holiday' ? 'DayOff' : undefined) : null} onClose={() => a.set({ show: null })} />}
    </Page>
  )
}

function Filters({ date }: { date: string | null }) {
  const a = useAddress()
  return (
    <>
      <UnitFilter />
      <DayStepper value={date ?? today()} onChange={(d) => a.set({ date: d >= today() ? null : d })} />
      <Button size="sm" icon="monitor" to={url('today/live', { unit: a.units }).slice(4)}>
        Live
      </Button>
    </>
  )
}

/** Lines that stand where the real ones will be, so nothing moves when they arrive. */
const Lines3 = ({ n = 3, h = 38 }: { n?: number; h?: number }) => (
  <div className="stack" style={{ gap: 10 }} aria-hidden>
    {Array.from({ length: n }, (_, i) => (
      <Skeleton key={i} h={h} r={10} />
    ))}
  </div>
)
const Calm = ({ icon, children }: { icon: IconName; children: ReactNode }) => (
  <p className="td-calm">
    <Icon name={icon} size={20} fill />
    {children}
  </p>
)

/* ----------------------------------------------------------------- units and departments */

function Places({ board, register }: { board: DayBoard | undefined; register: ((state?: string, extra?: Record<string, string | number>) => string) | null }) {
  const a = useAddress()
  const go = useNavigate()
  const by = a.get('by') === 'department' ? 'department' : 'unit'
  const rows = board && (by === 'unit' ? board.units : board.departments)
  const open = by === 'unit' ? (r: PlaceTally) => a.set({ unit: a.units.length === 1 && a.units[0] === r.id ? null : r.id }) : register ? (r: PlaceTally) => r.id != null && go(register(undefined, { department: r.id })) : undefined
  return (
    <Panel
      flush
      title="Attendance"
      sub="Present as part of present and absent"
      actions={
        <Segmented
          label="Grouped by"
          value={by}
          onChange={(v) => a.set({ by: v === 'unit' ? null : v })}
          options={[
            { value: 'unit', label: 'Units' },
            { value: 'department', label: 'Departments' },
          ]}
        />
      }
    >
      <Table
        rows={rows}
        loading={!board}
        rowKey={(r) => r.id ?? 0}
        onRow={open}
        caption={`Attendance by ${by}`}
        columns={[
          { key: 'name', head: by === 'unit' ? 'Unit' : 'Department', cell: (r) => <b>{r.name}</b>, sortBy: (r) => r.name, phone: 'title' },
          { key: 'bar', head: 'Everybody', phone: 'hide', width: 132, cell: (r) => <div className="td-bar"><SplitBar parts={GROUPS.map((g) => ({ tone: g.tone, value: r.tally[g.key], label: g.label }))} /></div> },
          { key: 'people', head: 'People', align: 'right', width: 82, cell: (r) => <span className="num">{count(r.tally.people)}</span>, sortBy: (r) => r.tally.people },
          { key: 'present', head: 'Present', align: 'right', width: 86, cell: (r) => <span className="num">{count(r.tally.present)}</span>, sortBy: (r) => r.tally.present },
          { key: 'absent', head: 'Absent', align: 'right', width: 82, cell: (r) => <span className="num">{count(r.tally.absent)}</span>, sortBy: (r) => r.tally.absent },
          { key: 'late', head: 'Late', align: 'right', width: 66, cell: (r) => <span className="num">{count(r.tally.late)}</span>, sortBy: (r) => r.tally.late },
          { key: 'rate', head: 'Rate', align: 'right', width: 74, phone: 'end', cell: (r) => <b className="num">{percent(r.tally.rate)}</b>, sortBy: (r) => r.tally.rate },
        ]}
        empty={<Empty icon="users-three" title="Nobody here yet">Add people to these units to see their attendance.</Empty>}
      />
    </Panel>
  )
}

function Trend({ days, pick }: { days: TrendDay[] | undefined; pick: (day: string) => void }) {
  return (
    <Panel title="Last 14 days" sub="Attendance, compared with the same weekday a week earlier">
      <div className="td-trend">
        {days ? (
          days.some((d) => d.rate != null) ? (
            <Lines
              label="Attendance in percent, last 14 days"
              zero={false}
              height={220}
              format={(n) => `${n} %`}
              data={days.map((d) => ({ label: showDay(d.date, 'short'), full: showDay(d.date, 'full'), values: [d.rate, d.rateBefore] }))}
              series={[
                { name: 'This day', color: 'var(--series-1)' },
                { name: 'A week earlier', color: 'var(--axis)' },
              ]}
              onPick={(i) => pick(days[i]!.date)}
            />
          ) : (
            <Empty icon="chart-line-up" title="No attendance in these days">The line begins with the first punches.</Empty>
          )
        ) : (
          <Skeleton h={250} r={12} />
        )}
      </div>
    </Panel>
  )
}

/* --------------------------------------------------------------------------- the side */

const TODO: Record<TodoKind, { icon: IconName; text: (n: number) => string; to: string; unit?: boolean }> = {
  Requests: { icon: 'clipboard-text', text: (n) => (n === 1 ? 'request waits for an answer' : 'requests wait for an answer'), to: 'time/requests?view=open', unit: true },
  Unknown: { icon: 'question', text: (n) => (n === 1 ? 'punch could not be counted' : 'punches could not be counted'), to: 'time/exceptions', unit: true },
  PhonePunches: { icon: 'device-mobile', text: (n) => (n === 1 ? 'phone punch to approve' : 'phone punches to approve'), to: 'time/exceptions?tab=waiting', unit: true },
  MissingPunch: { icon: 'clock-countdown', text: (n) => (n === 1 ? 'day with one punch only' : 'days with one punch only'), to: 'time/exceptions?tab=single', unit: true },
  NewTerminal: { icon: 'device-tablet', text: (n) => (n === 1 ? 'new terminal to install' : 'new terminals to install'), to: 'terminals/install' },
  FailedJobs: { icon: 'arrows-clockwise', text: (n) => (n === 1 ? 'transfer to a terminal failed' : 'transfers to terminals failed'), to: 'terminals/jobs' },
}

function Todos({ unit }: { unit: number[] }) {
  const { data } = useApi<Todo[]>('today/todo', { unit }, { every: 60_000 })
  return (
    <Panel title="To do" className="td-todo">
      {!data ? (
        <Lines3 />
      ) : data.length === 0 ? (
        <Calm icon="check-circle">Nothing waits for you.</Calm>
      ) : (
        <ul className="td-list">
          {data.map((d) => {
            const k = TODO[d.kind]
            const tail = k.unit ? url('', { unit }).slice(5).replace('?', k.to.includes('?') ? '&' : '?') : ''
            return (
              <li key={d.kind}>
                <Link to={`/${k.to}${tail}`} className="td-line">
                  <Icon name={k.icon} size={20} />
                  <span className="grow">
                    <b className="num">{count(d.count)}</b> {k.text(d.count)}
                  </span>
                  {d.since && <span className="faint sm nowrap">since {showDay(d.since, 'short')}</span>}
                  <Icon name="caret-right" size={15} />
                </Link>
              </li>
            )
          })}
        </ul>
      )}
    </Panel>
  )
}

function Inside({ unit }: { unit: number[] }) {
  const { data } = useApi<InsideNow>('today/inside', { unit }, { every: 60_000 })
  return (
    <Panel
      className="td-in"
      title="Inside now"
      sub={data ? `By the last punch, as of ${time(data.asOf)}` : 'By the last punch'}
      actions={
        <Button size="sm" kind="quiet" iconEnd="caret-right" to={url('today/inside', { unit }).slice(4)}>
          Names
        </Button>
      }
    >
      {!data ? (
        <Lines3 h={26} />
      ) : (
        <ul className="td-inside">
          <li>
            <span>Together</span>
            <b className="num td-big">
              <Num value={data.count} />
            </b>
          </li>
          {data.units.map((u) => (
            <li key={u.id}>
              <span className="truncate">{u.name}</span>
              <b className="num">
                <Num value={u.count} />
              </b>
            </li>
          ))}
        </ul>
      )}
    </Panel>
  )
}

function Late({ rows, total, all, past }: { rows: LatePerson[] | undefined; total: number | undefined; all: string | null; past: boolean }) {
  const me = useSession()
  return (
    <Panel
      title={past ? 'Late that day' : 'Late today'}
      actions={
        all && !!total && total > LATE ? (
          <Button size="sm" kind="quiet" iconEnd="caret-right" to={all}>
            All {count(total)}
          </Button>
        ) : undefined
      }
    >
      {!rows ? (
        <Lines3 />
      ) : rows.length === 0 ? (
        <Calm icon="check-circle">Nobody was late.</Calm>
      ) : (
        <ul className="td-list">
          {rows.map((r) => (
            <PersonLine key={r.employeeId} id={r.employeeId} may={me.can('people.view')} name={r.name} photoId={r.photoId} sub={[r.unit, r.shift && `shift ${r.shift}`].filter(Boolean).join(', ')} end={<Pill tone="late">{brief(r.lateMinutes)}</Pill>} />
          ))}
        </ul>
      )}
    </Panel>
  )
}

function PersonLine({ id, may, name, photoId, sub, end }: { id: number; may: boolean; name: string; photoId: string | null; sub: ReactNode; end?: ReactNode }) {
  const inner = (
    <>
      <span className="grow" style={{ minWidth: 0 }}>
        <Person name={name} sub={sub} src={file(photoId)} />
      </span>
      {end}
    </>
  )
  return (
    <li>
      {may ? (
        <Link to={`/people/${id}`} className="td-line">
          {inner}
        </Link>
      ) : (
        <div className="td-line">{inner}</div>
      )}
    </li>
  )
}

function Terminals({ unit }: { unit: number[] }) {
  const { data } = useApi<TerminalWatch>('today/terminals', { unit }, { every: 60_000 })
  const some = data?.silent.slice(0, 5)
  return (
    <Panel
      title="Terminals"
      sub={data ? `${count(data.online)} of ${count(data.total)} online` : 'Checking'}
      actions={
        <Button size="sm" kind="quiet" iconEnd="caret-right" to="/terminals">
          All
        </Button>
      }
    >
      {!data ? (
        <Lines3 n={1} />
      ) : !some!.length ? (
        <Calm icon="check-circle">{data.total ? 'All of them are in contact.' : 'No terminal here yet.'}</Calm>
      ) : (
        <ul className="td-list">
          {some!.map((s) => (
            <li key={s.id}>
              <Link to={`/terminals/${s.id}`} className="td-line">
                <Icon name="wifi-slash" size={20} data-tone="miss" style={{ color: 'var(--tone)' }} />
                <span className="grow td-two">
                  <b>{s.name}</b>
                  <span>
                    {s.lastSeen ? `Silent since ${when(s.lastSeen)}` : 'Never in contact'}, {people(s.people)}
                  </span>
                  {s.contact && (
                    <span>
                      {s.contact}
                      {s.phone && `, ${s.phone}`}
                    </span>
                  )}
                </span>
                <Icon name="caret-right" size={15} />
              </Link>
            </li>
          ))}
          {data.silent.length > 5 && <li className="sm faint td-more">and {count(data.silent.length - 5)} more</li>}
        </ul>
      )}
    </Panel>
  )
}

const soon = (d: string) => {
  const n = daysBetween(today(), d)
  return n === 0 ? 'Today' : n === 1 ? 'Tomorrow' : showDay(d, 'full').split(' ').slice(0, 3).join(' ')
}

function Occasions({ unit }: { unit: number[] }) {
  const { data } = useApi<Occasion[]>('today/occasions', { unit })
  return (
    <Panel title="Birthdays and anniversaries" sub="In the next seven days" actions={data && data.length > 5 ? <Button size="sm" kind="quiet" iconEnd="caret-right" to={url('people/changes', { show: 'birthdays', from: today(), to: addDays(today(), 6), unit }).slice(4)}>All</Button> : undefined}>
      {!data ? (
        <Lines3 n={2} />
      ) : !data.length ? (
        <Calm icon="calendar-blank">None this week.</Calm>
      ) : (
        <ul className="td-list">
          {data.slice(0, 5).map((o) => (
            <PersonLine key={`${o.employeeId}-${o.birthday}`} id={o.employeeId} may name={o.name} photoId={o.photoId} sub={o.birthday ? `Birthday, ${o.unit}` : `${o.years === 1 ? '1 year' : `${o.years} years`} with us, ${o.unit}`} end={<span className="sm nowrap faint">{soon(o.date)}</span>} />
          ))}
        </ul>
      )}
    </Panel>
  )
}

const PAPERS = { PoliceCheck: 'Police check', Medical: 'Medical check', Training: 'Training', GatePass: 'Gate pass', Contract: 'Contract', Licence: 'Licence', Other: 'Other document' }
function Documents({ unit }: { unit: number[] }) {
  const { data } = useApi<EndingDocuments>('today/documents', { unit })
  if (data && !data.people) return null
  return data ? (
    <Panel
      title="Documents ending"
      sub="Ended, or ending within 30 days"
      actions={
        <Button size="sm" kind="quiet" iconEnd="caret-right" to={url('people', { unit, documents: 30 }).slice(4)}>
          {people(data.people)}
        </Button>
      }
    >
      <ul className="td-list">
        {data.rows.slice(0, 5).map((d) => (
          <PersonLine key={d.id} id={d.employeeId} may name={d.name} photoId={d.photoId} sub={`${PAPERS[d.kind]}, ${d.unit}`} end={<Pill tone={d.validUntil < today() ? 'absent' : 'late'}>{d.validUntil < today() ? `Ended ${showDay(d.validUntil, 'short')}` : showDay(d.validUntil, 'short')}</Pill>} />
        ))}
      </ul>
    </Panel>
  ) : null
}

/* ------------------------------------------------------------- the people behind a figure */

function Who({ info, date, units, total, register, onClose }: { info: (typeof GROUPS)[number]; date: string | null; units: number[]; total: number | undefined; register: string | null; onClose: () => void }) {
  const me = useSession()
  const go = useNavigate()
  const q = { date, unit: units, group: info.group as Group }
  const list = usePages<GroupPerson>('today/people', q)
  return (
    <Drawer
      open
      width={620}
      title={info.label}
      sub={`${showDay(date ?? today(), 'full')}, ${people(list.total ?? total ?? 0)}`}
      onClose={onClose}
      footer={
        <>
          <Button icon="download-simple" href={url('today/people/export', q)} disabled={!list.total}>
            Excel
          </Button>
          {register && (
            <Button kind="primary" to={register} iconEnd="arrow-right">
              Daily register
            </Button>
          )}
        </>
      }
    >
      <div className="stack">
        <p className="muted">{info.help}</p>
        {list.error ? (
          <Note tone="absent">{list.error.message}</Note>
        ) : (
          <Table
            rows={list.rows}
            loading={list.loading}
            rowKey={(r) => r.employeeId}
            onRow={me.can('people.view') ? (r) => go(`/people/${r.employeeId}`) : undefined}
            onEnd={list.more}
            height="calc(100dvh - 250px)"
            caption={info.label}
            columns={[
              { key: 'name', head: 'Name', phone: 'title', cell: (r) => <Person name={r.name} sub={`${r.empNo}, ${r.unit}`} src={file(r.photoId)} /> },
              { key: 'detail', head: info.group === 'Present' ? 'Came in' : 'Detail', width: 230, cell: (r) => (info.group === 'Present' ? <span className="num">{time(r.firstIn)}{r.shift && `, shift ${r.shift}`}</span> : <span className="sm">{r.detail ? [r.detail, r.shift && `shift ${r.shift}`].filter(Boolean).join(', ') : r.shift ? `Shift ${r.shift}` : '–'}</span>) },
            ]}
            empty={<Empty icon="users-three" title="Nobody">{date ? 'On this day nobody was in this group.' : 'At the moment nobody is in this group.'}</Empty>}
          />
        )}
      </div>
    </Drawer>
  )
}
