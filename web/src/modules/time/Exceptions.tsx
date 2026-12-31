import { useState } from 'react'
import { useNavigate } from 'react-router'
import type { AcceptInput, AwayRow, Counted, ExceptionCounts, IssueKind, IssueRow, IssueState, RegisterRow, WaitingRow } from '@/api/time'
import type { PersonChoice } from '@/api/platform'
import { call, fieldError, file, url, useApi, useSend } from '@/app/api'
import { useSession } from '@/app/session'
import { addDays, monthOf, showDay, showRange, today } from '@/lib/dates'
import { BulkBar, Button, Checkbox, Combobox, DateField, Dialog, Empty, type IconName, Icon, Note, NumberField, Page, Panel, Person, Pill, RangeField, SelectField, Table, Tabs, type Tone, count } from '@/ui'
import { BulkFix } from './BulkFix.tsx'
import { DayDrawer } from './DayDrawer.tsx'
import { days, FilterBar, minutesOf, momentOf, peopleWord, PunchTime, ReasonField, UnitFilter, useAddress, usePages, usePeopleFilters } from './parts.tsx'

type Paged<T> = { rows: T[]; total: number }
type Tab = 'issues' | 'waiting' | 'single' | 'away'
const KINDS: Record<IssueKind, { label: string; tone: Tone; icon: IconName; help: string }> = {
  UnknownNumber: { label: 'Unknown number', tone: 'miss', icon: 'question', help: 'Nobody has this number on the terminal' },
  NotRecognised: { label: 'Not recognised', tone: 'late', icon: 'user-focus', help: 'The terminal saw a face it does not know' },
  Blocked: { label: 'Blocked', tone: 'absent', icon: 'prohibit', help: 'This person may not punch at the moment' },
  Left: { label: 'Has left', tone: 'away', icon: 'sign-out', help: 'This person left the company before' },
  OutsideArea: { label: 'Outside the area', tone: 'holiday', icon: 'map-pin', help: 'The phone was too far from the work place' },
  WrongClock: { label: 'Wrong clock', tone: 'half', icon: 'clock-countdown', help: 'The time cannot be right' },
  MonthClosed: { label: 'Month closed', tone: 'brand', icon: 'lock', help: 'The month was already closed. Reopen it to count this punch' },
}
const stamp = (at: string) => (
  <span className="nowrap">
    {at.slice(0, 10) === today() ? 'Today' : showDay(at.slice(0, 10), at.slice(0, 4) === today().slice(0, 4) ? 'short' : 'normal')}, <b className="num">{at.slice(11, 16)}</b>
  </span>
)

export default function Exceptions() {
  const a = useAddress()
  const tab = (['issues', 'waiting', 'single', 'away'] as const).find((t) => t === a.get('tab')) ?? 'issues'
  const { data } = useApi<ExceptionCounts>('time/exceptions/counts', {}, { every: 60_000 })
  return (
    <Page wide title="Exceptions" lead="Punches that could not be counted, and days that need somebody to look at them.">
      <Tabs<Tab>
        label="Exceptions"
        value={tab}
        onChange={(t) => a.set({ tab: t === 'issues' ? null : t, state: null })}
        tabs={[
          { value: 'issues', label: 'Not counted', count: data?.issues },
          { value: 'waiting', label: 'To approve', count: data?.waiting },
          { value: 'single', label: 'One punch only', count: data?.single },
          { value: 'away', label: 'Absent in a row' },
        ]}
      />
      {tab === 'issues' ? <Issues /> : tab === 'waiting' ? <Waiting /> : tab === 'single' ? <Single /> : <Away />}
    </Page>
  )
}

/** A period that came with the address, such as the month being closed. */
function PeriodChip() {
  const a = useAddress()
  const [from, to] = [a.get('from'), a.get('to')]
  return from && to ? (
    <Button size="sm" kind="tint" iconEnd="x" onClick={() => a.set({ from: null, to: null })}>
      {showRange(from, to)}
    </Button>
  ) : null
}

/** The picture taken at the punch, large when pressed. */
function Shot({ id, label }: { id: string | null; label: string }) {
  const [big, setBig] = useState(false)
  if (!id)
    return (
      <span className="time-shot" title="No picture">
        <Icon name="user-square" size={22} />
      </span>
    )
  return (
    <span data-stop>
      <button type="button" className="time-shot" aria-label={`Show the picture, ${label}`} onClick={() => setBig(true)}>
        <img src={file(id)!} alt="" loading="lazy" />
      </button>
      {big && (
        <Dialog open title={label} width={440} onClose={() => setBig(false)}>
          <img src={file(id)!} alt={label} style={{ width: '100%', borderRadius: 10 }} />
        </Dialog>
      )}
    </span>
  )
}

/* ------------------------------------------------------------------- not counted */

function Issues() {
  const me = useSession()
  const a = useAddress()
  const may = me.can('time.correct')
  const state = (['Accepted', 'Ignored'] as const).find((s) => s === a.get('state')) ?? 'Open'
  const kind = a.get('kind') as IssueKind | null
  const list = usePages<Paged<IssueRow>>('time/issues', { state, kind, unit: a.ids('unit'), number: a.get('number'), from: a.get('from'), to: a.get('to') }, 100, 60_000)
  const rows = list.rows as IssueRow[] | undefined
  const [picked, setPicked] = useState<Set<string | number>>(new Set())
  const [accept, setAccept] = useState<IssueRow[] | null>(null)
  const [ignore, setIgnore] = useState<IssueRow[] | null>(null)
  const reopen = useSend((ids: number[]) => call<Counted>('POST', 'time/issues/reopen', { ids, sameNumber: false, reason: null }), { areas: ['time'], done: 'Open again' })
  const chosen = rows?.filter((r) => picked.has(r.id)) ?? []
  const done = () => {
    setAccept(null)
    setIgnore(null)
    setPicked(new Set())
  }
  return (
    <>
      <div className="filters time-filters">
        <SelectField<IssueState>
          size="sm"
          aria-label="State"
          value={state}
          onChange={(s) => (setPicked(new Set()), a.set({ state: s === 'Open' ? null : s }))}
          options={[
            { value: 'Open', label: 'Open' },
            { value: 'Accepted', label: 'Accepted' },
            { value: 'Ignored', label: 'Ignored' },
          ]}
        />
        <SelectField size="sm" aria-label="Kind" value={kind ?? 'all'} onChange={(k) => a.set({ kind: k === 'all' ? null : k })} options={[{ value: 'all', label: 'All kinds' }, ...Object.entries(KINDS).map(([value, k]) => ({ value, label: k.label }))]} />
        <UnitFilter />
        <PeriodChip />
        {a.get('number') && (
          <Button size="sm" kind="tint" iconEnd="x" onClick={() => a.set({ number: null })}>
            Number {a.get('number')}
          </Button>
        )}
      </div>
      {list.error && !rows ? (
        <Note tone="absent">{list.error.message}</Note>
      ) : (
        <Panel flush>
          <Table
            rows={rows}
            loading={list.loading}
            stale={list.stale}
            rowKey={(r) => r.id}
            onEnd={list.more}
            height="max(calc(100dvh - 330px), var(--time-list))"
            selected={may && state === 'Open' ? picked : undefined}
            onSelect={may && state === 'Open' ? setPicked : undefined}
            caption="Punches that were not counted"
            columns={[
              { key: 'photo', head: '', label: 'Picture', width: 62, phone: 'hide', cell: (r) => <Shot id={r.photoId} label={`${KINDS[r.kind].label}, ${r.at.slice(11, 16)}`} /> },
              { key: 'at', head: 'When', phone: 'title', width: 150, cell: (r) => stamp(r.at) },
              {
                key: 'kind',
                head: 'What',
                width: 170,
                phone: 'end',
                cell: (r) => (
                  <Pill tone={KINDS[r.kind].tone} icon={KINDS[r.kind].icon} title={KINDS[r.kind].help}>
                    {KINDS[r.kind].label}
                  </Pill>
                ),
              },
              {
                key: 'who',
                head: 'Who',
                cell: (r) => (
                  <span className="time-two-lines">
                    <span>{r.employee ? `${r.employee}, ${r.empNo}` : r.deviceNo ? `Number ${r.deviceNo}` : 'Unknown'}</span>
                    <span className="sm faint">
                      {r.name && !r.employee ? `${r.name} on the terminal` : r.hint ? `Perhaps ${r.hint.name}` : (r.note ?? '')}
                      {r.sameNumber > 0 && (
                        <button type="button" className="link" onClick={() => a.set({ number: r.deviceNo })}>
                          {' '}
                          {r.sameNumber} more with this number
                        </button>
                      )}
                    </span>
                  </span>
                ),
              },
              { key: 'where', head: 'Terminal', phone: 'hide', cell: (r) => <span className="time-two-lines"><span>{r.terminal ?? 'Phone'}</span><span className="sm faint">{r.unit}</span></span> },
              state !== 'Open' && { key: 'by', head: 'Decided by', cell: (r) => <span className="time-two-lines"><span>{r.handledBy ?? 'FaceMarq'}</span><span className="sm faint">{r.note}</span></span> },
              may &&
                state !== 'Accepted' && {
                  key: 'do',
                  head: '',
                  label: 'Decide',
                  align: 'right' as const,
                  width: 170,
                  cell: (r: IssueRow) =>
                    state === 'Open' ? (
                      <span className="row nowrap" style={{ gap: 6, justifyContent: 'flex-end' }}>
                        <Button size="sm" kind="tint" onClick={() => setAccept([r])}>
                          Accept
                        </Button>
                        <Button size="sm" kind="quiet" onClick={() => setIgnore([r])}>
                          Ignore
                        </Button>
                      </span>
                    ) : (
                      <Button size="sm" kind="quiet" busy={reopen.isPending && reopen.variables[0] === r.id} onClick={() => reopen.mutate([r.id])}>
                        Open again
                      </Button>
                    ),
                },
            ]}
            empty={
              <Empty icon={state === 'Open' && !kind ? 'check-circle' : 'tray'} title={state === 'Open' && !kind ? 'Nothing to look at' : 'Nothing here'}>
                {state === 'Open' && !kind ? 'Every punch could be given to a person.' : 'No punch fits this choice.'}
              </Empty>
            }
          />
        </Panel>
      )}
      <BulkBar selected={picked} noun={picked.size === 1 ? 'punch' : 'punches'} onClear={() => setPicked(new Set())}>
        <Button size="sm" kind="quiet" icon="user-check" onClick={() => setAccept(chosen)}>
          Accept
        </Button>
        <Button size="sm" kind="quiet" icon="x-circle" onClick={() => setIgnore(chosen)}>
          Ignore
        </Button>
      </BulkBar>
      {accept && <AcceptDialog rows={accept} onClose={() => setAccept(null)} onDone={done} />}
      {ignore && <IgnoreDialog rows={ignore} onClose={() => setIgnore(null)} onDone={done} />}
    </>
  )
}

function AcceptDialog({ rows, onClose, onDone }: { rows: IssueRow[]; onClose: () => void; onDone: () => void }) {
  const one = rows.length === 1 ? rows[0]! : null
  const known = rows.every((r) => r.employeeId)
  // a wrong clock says nothing about when it was, so both day and time are asked for
  const clockless = one?.kind === 'WrongClock'
  const [day, setDay] = useState<string | null>(clockless ? null : rows[0]!.at.slice(0, 10))
  const [text, setText] = useState('')
  const [person, setPerson] = useState<number | null>(one?.employeeId ?? one?.hint?.id ?? null)
  const [same, setSame] = useState(false)
  const [at, setAt] = useState<number | null>(one && !clockless ? minutesOf(one.at.slice(0, 10), one.at) : null)
  const [reason, setReason] = useState('')
  const found = useApi<PersonChoice[]>('choices/people', { q: text }, { keep: true })
  const options = (found.data ?? []).map((p) => ({ value: p.id, label: p.name, hint: `${p.empNo}, ${p.unit}` }))
  // the suggested person stays in the list whatever is typed
  if (one?.hint && !options.some((o) => o.value === one.hint!.id)) options.unshift({ value: one.hint.id, label: one.hint.name, hint: one.hint.empNo })
  const moved = one && day && at != null && momentOf(day, at).slice(0, 16) !== one.at.slice(0, 16)
  const send = useSend((b: AcceptInput) => call<Counted>('POST', 'time/issues/accept', b), { areas: ['time'], done: (r) => (r.count === 1 ? 'Punch counted' : `${r.count} punches counted`), after: onDone })
  return (
    <Dialog
      open
      onClose={onClose}
      width={520}
      dirty={!!reason || undefined}
      title={one ? 'Accept this punch' : `Accept ${rows.length} punches`}
      sub={one ? `${KINDS[one.kind].label}. ${KINDS[one.kind].help}.` : undefined}
      onSubmit={() => send.mutate({ ids: rows.map((r) => r.id), employeeId: known ? null : person, at: moved ? momentOf(day, at!) : null, sameNumber: same && !moved, reason })}
      footer={
        <>
          <Button kind="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button kind="primary" submit busy={send.isPending}>
            Accept
          </Button>
        </>
      }
    >
      <div className="stack">
        {one?.photoId && <img className="time-accept-photo" src={file(one.photoId)!} alt="Taken at the punch" />}
        {known ? (
          <p>
            Counts for <b>{[...new Set(rows.map((r) => r.employee))].slice(0, 5).join(', ')}</b>
            {new Set(rows.map((r) => r.employeeId)).size > 5 ? ' and others' : ''}.
          </p>
        ) : (
          <Combobox label={rows.some((r) => r.employeeId) ? 'Whose are the punches without a name' : 'Whose punch is it'} options={options} value={person} onChange={setPerson} onSearch={setText} loading={found.isFetching} placeholder="Name or number" error={fieldError(send.error, 'employeeId')} hint={one?.hint && person === one.hint.id ? 'Suggested, because the name or number is alike' : undefined} />
        )}
        {one && (
          <div>
            <div className="row wrap" style={{ gap: 12, alignItems: 'flex-start' }}>
              {clockless && (
                <div style={{ width: 180 }}>
                  <DateField label="Right day" value={day} onChange={setDay} max={today()} />
                </div>
              )}
              <PunchTime label={clockless ? 'Right time' : 'Time'} value={at} onChange={setAt} error={fieldError(send.error, 'at')} />
            </div>
            {moved && !clockless && <p className="sm muted">The punch will count at {momentOf(day, at!).slice(11, 16)} instead of {one.at.slice(11, 16)}.</p>}
          </div>
        )}
        {one && one.sameNumber > 0 && !moved && (
          <Checkbox checked={same} onChange={setSame}>
            Also the {one.sameNumber} other open {one.sameNumber === 1 ? 'punch' : 'punches'} with number {one.deviceNo}
          </Checkbox>
        )}
        <ReasonField value={reason} onChange={setReason} error={fieldError(send.error, 'reason')} options={['Number was new', 'Recognised in the picture', 'Terminal had a wrong time', 'Allowed to work']} />
      </div>
    </Dialog>
  )
}

function IgnoreDialog({ rows, onClose, onDone }: { rows: IssueRow[]; onClose: () => void; onDone: () => void }) {
  const one = rows.length === 1 ? rows[0]! : null
  const [reason, setReason] = useState('')
  const [same, setSame] = useState(false)
  const send = useSend(() => call<Counted>('POST', 'time/issues/ignore', { ids: rows.map((r) => r.id), sameNumber: same, reason: reason || null }), { areas: ['time'], done: (r) => (r.count === 1 ? 'Punch ignored' : `${r.count} punches ignored`), after: onDone })
  return (
    <Dialog
      open
      onClose={onClose}
      width={480}
      title={one ? 'Ignore this punch' : `Ignore ${rows.length} punches`}
      sub="It stays in the list of ignored punches and can be opened again."
      onSubmit={() => send.mutate()}
      footer={
        <>
          <Button kind="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button kind="primary" submit busy={send.isPending}>
            Ignore
          </Button>
        </>
      }
    >
      <div className="stack">
        {one && one.sameNumber > 0 && (
          <Checkbox checked={same} onChange={setSame}>
            Also the {one.sameNumber} other open {one.sameNumber === 1 ? 'punch' : 'punches'} with number {one.deviceNo}
          </Checkbox>
        )}
        <ReasonField label="Reason, if you like" value={reason} onChange={setReason} error={fieldError(send.error, 'reason')} options={['Visitor', 'Test punch', 'Passer-by', 'Punched twice']} />
      </div>
    </Dialog>
  )
}

/* -------------------------------------------------------------------- to approve */

function Waiting() {
  const me = useSession()
  const may = me.can('time.correct')
  const a = useAddress()
  const list = usePages<Paged<WaitingRow>>('time/waiting', { unit: a.ids('unit'), from: a.get('from'), to: a.get('to') }, 100, 60_000)
  const rows = list.rows as WaitingRow[] | undefined
  const [picked, setPicked] = useState<Set<string | number>>(new Set())
  const [refuse, setRefuse] = useState<number[] | null>(null)
  const [note, setNote] = useState('')
  const decide = useSend((b: { ids: number[]; accept: boolean; note: string | null }) => call<Counted>('POST', 'time/waiting/decide', b), {
    areas: ['time'],
    done: (r, b) => `${r.count === 1 ? '1 punch' : `${r.count} punches`} ${b.accept ? 'approved' : 'refused'}`,
    after: () => {
      setPicked(new Set())
      setRefuse(null)
      setNote('')
    },
  })
  return (
    <>
      <div className="filters time-filters">
        <UnitFilter />
        <PeriodChip />
      </div>
      {list.error && !rows ? (
        <Note tone="absent">{list.error.message}</Note>
      ) : (
        <Panel flush>
          <Table
            rows={rows}
            loading={list.loading}
            rowKey={(r) => r.id}
            onEnd={list.more}
            height="max(calc(100dvh - 280px), var(--time-list))"
            selected={may ? picked : undefined}
            onSelect={may ? setPicked : undefined}
            caption="Punches waiting for approval"
            columns={[
              { key: 'photo', head: '', label: 'Picture', width: 62, phone: 'hide', cell: (r) => <Shot id={r.photoId} label={`${r.name}, ${r.at.slice(11, 16)}`} /> },
              { key: 'who', head: 'Person', phone: 'title', width: 214, cell: (r) => <Person name={r.name} sub={`${r.empNo} · ${r.unit}`} /> },
              { key: 'at', head: 'When', phone: 'end', width: 136, cell: (r) => stamp(r.at) },
              {
                key: 'where',
                head: 'Where',
                width: 220,
                cell: (r) =>
                  r.metres == null ? (
                    <span className="muted">Place not known</span>
                  ) : r.allowed != null && r.metres > r.allowed ? (
                    <Pill tone="late" icon="map-pin">
                      {count(r.metres)} m away, {count(r.allowed)} m allowed
                    </Pill>
                  ) : (
                    <Pill tone="ok" icon="map-pin">
                      At the work place
                    </Pill>
                  ),
              },
              { key: 'face', head: 'Face', width: 104, cell: (r) => (r.score == null ? <span className="muted">Not compared</span> : `${Math.round(r.score * 100)}% alike`) },
              { key: 'note', head: 'Note', width: 140, phone: 'hide', cell: (r) => r.note ?? <span className="faint">–</span> },
              may && {
                key: 'do',
                head: '',
                label: 'Decide',
                align: 'right' as const,
                width: 180,
                cell: (r: WaitingRow) => (
                  <span className="row nowrap" style={{ gap: 6, justifyContent: 'flex-end' }}>
                    <Button size="sm" kind="tint" busy={decide.isPending && decide.variables.ids[0] === r.id} onClick={() => decide.mutate({ ids: [r.id], accept: true, note: null })}>
                      Approve
                    </Button>
                    <Button size="sm" kind="quiet" onClick={() => setRefuse([r.id])}>
                      Refuse
                    </Button>
                  </span>
                ),
              },
            ]}
            empty={
              <Empty icon="check-circle" title="Nothing waits for approval">
                Punches from phones come here when the settings ask for approval, the place is too far away or the face is not sure.
              </Empty>
            }
          />
        </Panel>
      )}
      <BulkBar selected={picked} noun={picked.size === 1 ? 'punch' : 'punches'} onClear={() => setPicked(new Set())}>
        <Button size="sm" kind="quiet" icon="check" onClick={() => decide.mutate({ ids: [...picked].map(Number), accept: true, note: null })}>
          Approve
        </Button>
        <Button size="sm" kind="quiet" icon="x" onClick={() => setRefuse([...picked].map(Number))}>
          Refuse
        </Button>
      </BulkBar>
      {refuse && (
        <Dialog
          open
          title={refuse.length === 1 ? 'Refuse this punch' : `Refuse ${refuse.length} punches`}
          sub="It will not count. It stays visible on the day and can still be counted there."
          onClose={() => setRefuse(null)}
          onSubmit={() => decide.mutate({ ids: refuse, accept: false, note: note || null })}
          footer={
            <>
              <Button kind="quiet" onClick={() => setRefuse(null)}>
                Cancel
              </Button>
              <Button kind="primary" submit busy={decide.isPending}>
                Refuse
              </Button>
            </>
          }
        >
          <ReasonField value={note} onChange={setNote} error={fieldError(decide.error, 'reason')} options={['Not at the work place', 'Another person in the picture', 'Was not working']} />
        </Dialog>
      )}
    </>
  )
}

/* --------------------------------------------------------------------- one punch */

function Single() {
  const me = useSession()
  const may = me.can('time.correct')
  const a = useAddress()
  const filters = usePeopleFilters()
  const range = { from: a.get('from') ?? addDays(today(), -30), to: a.get('to') ?? today() }
  const list = usePages<Paged<RegisterRow>>('time/single', { ...range, ...filters }, 200)
  const rows = list.rows as RegisterRow[] | undefined
  const key = (r: RegisterRow) => `${r.employeeId}|${r.day.date}`
  const [picked, setPicked] = useState<Set<string | number>>(new Set())
  const [fixing, setFixing] = useState(false)
  const [open, setOpen] = useState<{ id: number; date: string } | null>(null)
  return (
    <>
      <div className="row wrap" style={{ gap: 10, alignItems: 'flex-start' }}>
        <RangeField size="sm" value={range} onChange={(r) => a.set(r)} />
        <FilterBar />
      </div>
      {list.error && !rows ? (
        <Note tone="absent">{list.error.message}</Note>
      ) : (
        <Panel flush>
          <Table
            rows={rows}
            loading={list.loading}
            stale={list.stale}
            rowKey={key}
            onRow={(r) => setOpen({ id: r.employeeId, date: r.day.date })}
            onEnd={list.more}
            height="max(calc(100dvh - 330px), var(--time-list))"
            selected={may ? picked : undefined}
            onSelect={may ? setPicked : undefined}
            caption="Days with one punch only"
            columns={[
              { key: 'who', head: 'Person', phone: 'title', cell: (r) => <Person name={r.name} src={file(r.photoId)} sub={[r.empNo, r.unit, r.department].filter(Boolean).join(' · ')} /> },
              { key: 'day', head: 'Day', phone: 'end', width: 150, cell: (r) => <span className="nowrap">{showDay(r.day.date, 'weekday')}, {showDay(r.day.date, 'short')}</span> },
              { key: 'shift', head: 'Shift', width: 90, cell: (r) => r.day.shift ?? <span className="faint">–</span> },
              { key: 'at', head: 'Only punch', align: 'right', width: 130, cell: (r) => <span className="num">{r.day.punches[0]?.at.slice(11, 16)}</span> },
              {
                key: 'guess',
                head: 'Probably missing',
                width: 170,
                phone: 'hide',
                cell: (r) => {
                  const { punches, shiftStart, shiftEnd, timed, date } = r.day
                  if (!timed || shiftStart == null || shiftEnd == null || !punches[0]) return <span className="faint">–</span>
                  const at = minutesOf(date, punches[0].at)
                  const end = shiftEnd <= shiftStart ? shiftEnd + 1440 : shiftEnd
                  return Math.abs(at - shiftStart) <= Math.abs(at - end) ? 'The way out' : 'The way in'
                },
              },
            ]}
            empty={
              <Empty icon="check-circle" title="No day with one punch only">
                In this period everybody who came also punched out.
              </Empty>
            }
          />
        </Panel>
      )}
      <BulkBar selected={picked} noun={picked.size === 1 ? 'day' : 'days'} onClear={() => setPicked(new Set())}>
        <Button size="sm" kind="quiet" icon="clock-clockwise" onClick={() => setFixing(true)}>
          Add missing punches
        </Button>
      </BulkBar>
      {fixing && (
        <BulkFix
          days={[...picked].map((k) => ({ employeeId: Number(String(k).split('|')[0]), date: String(k).split('|')[1]! }))}
          onClose={() => setFixing(false)}
          onDone={() => {
            setFixing(false)
            setPicked(new Set())
          }}
        />
      )}
      {open && <DayDrawer id={open.id} date={open.date} onDate={(d) => setOpen({ ...open, date: d })} onClose={() => setOpen(null)} />}
    </>
  )
}

/* ---------------------------------------------------------------- absent in a row */

function Away() {
  const go = useNavigate()
  const a = useAddress()
  const filters = usePeopleFilters()
  const n = Math.min(90, Math.max(1, Number(a.get('days')) || 3))
  const list = usePages<Paged<AwayRow>>('time/away', { days: n, ...filters }, 100)
  const rows = list.rows as AwayRow[] | undefined
  return (
    <>
      <div className="row wrap" style={{ gap: 10, alignItems: 'flex-start' }}>
        <div className="row nowrap" style={{ gap: 8 }}>
          <span className="sm muted">Absent for at least</span>
          <div style={{ width: 70 }}>
            <NumberField size="sm" aria-label="Days in a row" value={n} onChange={(v) => v && a.set({ days: v === 3 ? null : v })} />
          </div>
          <span className="sm muted">{n === 1 ? 'day' : 'days'}</span>
        </div>
        <FilterBar />
        <Button size="sm" icon="file-xls" href={url('time/away/export', { days: n, ...filters })}>
          Excel
        </Button>
      </div>
      {list.error && !rows ? (
        <Note tone="absent">{list.error.message}</Note>
      ) : (
        <Panel flush foot={list.total ? <span className="sm muted">{peopleWord(list.total)}. Weekly offs, holidays and leave do not count as absent days, and today is left out.</span> : undefined}>
          <Table
            rows={rows}
            loading={list.loading}
            stale={list.stale}
            rowKey={(r) => r.employeeId}
            onRow={(r) => go(`/time/person/${r.employeeId}?month=${monthOf(r.lastDay ?? today())}`)}
            onEnd={list.more}
            height="max(calc(100dvh - 350px), var(--time-list))"
            caption="People absent for several days in a row"
            columns={[
              { key: 'who', head: 'Person', phone: 'title', cell: (r) => <Person name={r.name} src={file(r.photoId)} sub={[r.empNo, r.unit, r.department].filter(Boolean).join(' · ')} /> },
              { key: 'days', head: 'Absent for', phone: 'end', width: 140, cell: (r) => <Pill tone="absent">{days(r.days)}</Pill> },
              { key: 'last', head: 'Last seen', width: 170, cell: (r) => (r.lastDay ? showDay(r.lastDay) : 'More than 6 months ago') },
              {
                key: 'phone',
                head: 'Phone',
                width: 170,
                cell: (r) =>
                  r.phone ? (
                    <a className="link num" href={`tel:${r.phone}`}>
                      {r.phone}
                    </a>
                  ) : (
                    <span className="faint">–</span>
                  ),
              },
            ]}
            empty={
              <Empty icon="check-circle" title={`Nobody was absent for ${days(n)} in a row`}>
                People appear here when they miss that many working days without leave.
              </Empty>
            }
          />
        </Panel>
      )}
    </>
  )
}
