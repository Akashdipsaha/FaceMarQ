import { type CSSProperties, useEffect, useState } from 'react'
import { useNavigate, useParams } from 'react-router'
import type { Changed, JobInput, JobKind, PlaceOnTerminal, ReplaceInput, SendResult, TerminalDetail, TerminalFamily, TerminalInput, TerminalJobsPage, TerminalList, TerminalPeoplePage, TerminalPersonRow, TerminalPunchRow } from '@/api/terminals'
import { call, fieldError, file, useApi, useSend } from '@/app/api'
import { useLive } from '@/app/live'
import { screens } from '@/app/screens'
import { useSession } from '@/app/session'
import { type Day, addDays, today } from '@/lib/dates'
import { Avatar, BulkBar, Button, Combobox, DayStepper, DefList, Dialog, Empty, IconButton, Menu, Meter, Note, Page, Panel, Person, Pill, type Range, RangeField, Search, SelectField, Skeleton, Stat, Table, Tabs, TextField, confirm, count, useUnsaved } from '@/ui'
import { JobTable } from './JobTable'
import { type Draft, LinkOff, Newer, Pager, PlaceFields, Retry, State, emptyDraft, useAddress, useFresh, useHeld, usePeopleOn, useSlow } from './parts'
import { clockOff, clockWords, clockWrong, families, local, modes, moment, people, places, plural, sentWords, since } from './words'

type Tab = 'overview' | 'people' | 'jobs' | 'punches' | 'settings'

export default function Terminal() {
  const id = Number(useParams().id)
  const at = useAddress()
  const { can } = useSession()
  useFresh(id)
  const detail = useApi<TerminalDetail>(`terminals/${id}`, {}, { every: 20_000, keep: false })
  const list = useApi<TerminalList>('terminals')
  const d = detail.data
  const back = { to: '/devices', label: 'Devices' }
  if (detail.error && !d)
    return (
      <Page title="Device" back={back}>
        <Retry error={detail.error} again={() => void detail.refetch()} />
      </Page>
    )
  if (!d)
    return (
      <Page title="Device" back={back}>
        <Skeleton h={42} />
        <div className="grid" style={{ '--min': '150px' } as CSSProperties}>
          {[1, 2, 3, 4].map((i) => <Skeleton key={i} h={116} r={18} />)}
        </div>
        <Skeleton h={330} r={18} />
      </Page>
    )
  const t = d.terminal
  const device = t.family !== 'Kiosk'
  const tab = (at.text('tab') || 'overview') as Tab
  const go = (v: Tab) => at.set({ tab: v === 'overview' ? null : v, place: null, q: null, state: null })
  return (
    <Page title={t.name} back={back} lead={<span className="row wrap" style={{ gap: 10 }}><State t={t} /> {since(t)}</span>} actions={t.own && t.state !== 'Retired' && device && can('terminals.send') && <Actions d={d} />}>
      {device && <LinkOff link={list.data?.link} />}
      <Tabs<Tab>
        label="About this device"
        value={tab}
        onChange={go}
        tabs={[
          { value: 'overview', label: 'Overview', icon: 'device-tablet' },
          { value: 'people', label: 'People', icon: 'users-three', count: t.people },
          { value: 'jobs', label: 'Jobs', icon: 'list-checks', count: t.openJobs || undefined, hidden: !device },
          { value: 'punches', label: 'Punches', icon: 'clock' },
          { value: 'settings', label: 'Settings', icon: 'gear', hidden: !t.own || !can('terminals.manage') },
        ]}
      />
      {(tab === 'overview' || tab === 'people') && <Attention d={d} removalsOnly={tab === 'people'} />}
      {tab === 'overview' && <Overview d={d} />}
      {tab === 'people' && <People d={d} />}
      {tab === 'jobs' && device && <TerminalJobs id={id} />}
      {tab === 'punches' && <Punches d={d} />}
      {tab === 'settings' && t.own && can('terminals.manage') && <Settings key={`${id} ${t.state === 'Retired'}`} d={d} />}
    </Page>
  )
}

/* ------------------------------------------------------------------ actions */

const said: Partial<Record<JobKind, string>> = { SetClock: 'The clock is set when the device calls in.', ReadInfo: 'The device is asked when it calls in.', RemoveManagers: 'The managers are removed when the device calls in.', ReadPunches: 'The punches are read when the device calls in. Known ones are not counted twice.' }

function useJob(id: number, after?: () => void) {
  return useSend((j: Partial<JobInput> & { kind: JobKind }) => call<Changed>('POST', `terminals/${id}/jobs`, { from: null, to: null, all: false, ...j } satisfies JobInput), {
    areas: ['terminals'],
    done: (r, j) => (r.count === 0 ? 'This is already waiting for the device.' : (said[j.kind] ?? `${plural(r.count, 'face')} will be fetched.`)),
    after,
  })
}

function Actions({ d }: { d: TerminalDetail }) {
  const { can } = useSession()
  const t = d.terminal
  const go = useNavigate()
  const [reading, setReading] = useState(false)
  const [range, setRange] = useState<Range>({ from: addDays(today(), -1), to: today() })
  const job = useJob(t.id, () => setReading(false))
  const fetchFaces = async () => {
    const missing = d.facesToFetch
    if (missing === 0 && !(await confirm({ title: 'Fetch all faces again?', body: 'Every face on this device is already stored in FaceMarQ. Fetching them again replaces the stored ones.', action: 'Fetch all again' }))) return
    job.mutate({ kind: 'FetchFace', all: missing === 0 })
  }
  return (
    <>
      <Button icon="clock" busy={job.isPending && job.variables?.kind === 'SetClock'} onClick={() => job.mutate({ kind: 'SetClock' })}>
        Set clock
      </Button>
      <Button icon="arrows-clockwise" busy={job.isPending && job.variables?.kind === 'ReadInfo'} onClick={() => job.mutate({ kind: 'ReadInfo' })}>
        Read info
      </Button>
      <Menu
        trigger={<Button iconEnd="caret-down">More</Button>}
        items={[
          { label: 'Read punches again', icon: 'clock-clockwise', onSelect: () => (job.reset(), setReading(true)) },
          { label: 'Fetch faces of all', icon: 'download-simple', disabled: t.people - t.noFace <= 0, end: d.facesToFetch ? count(d.facesToFetch) : undefined, onSelect: () => void fetchFaces() },
          { label: 'Send people', icon: 'paper-plane-tilt', onSelect: () => go(`/devices/send?terminals=${t.id}`) },
          {
            label: 'Remove managers',
            icon: 'key',
            hidden: !can('terminals.manage'),
            onSelect: async () => {
              if (await confirm({ title: 'Remove all managers from this device?', body: 'Anyone at the device can then open its menu until a new manager is set there. Use this when nobody knows the manager any more.', action: 'Remove managers', danger: true })) job.mutate({ kind: 'RemoveManagers' })
            },
          },
        ]}
      />
      <Dialog
        open={reading}
        onClose={() => setReading(false)}
        title="Read punches again"
        sub="For punches that are on the device but not in FaceMarQ. Punches that are already here are not counted twice."
        onSubmit={() => job.mutate({ kind: 'ReadPunches', from: `${range.from}T00:00:00`, to: `${range.to}T23:59:59` })}
        footer={
          <>
            <Button onClick={() => setReading(false)}>Cancel</Button>
            <Button kind="primary" submit busy={job.isPending}>
              Read punches
            </Button>
          </>
        }
      >
        <div className="stack">
          <RangeField label="Period" value={range} onChange={setRange} maxDays={62} />
          {job.error?.field && <Note tone="absent">{job.error.message}</Note>}
        </div>
      </Dialog>
    </>
  )
}

/* ------------------------------------------------------- what needs a person */

/** All of it on the overview. On the list of people only what is about them. */
function Attention({ d, removalsOnly }: { d: TerminalDetail; removalsOnly: boolean }) {
  const { can } = useSession()
  const t = d.terminal
  const at = useAddress()
  const job = useJob(t.id)
  const removals = useSend((employees: number[]) => call<Changed>('POST', `terminals/${t.id}/removals`, { employees }), { areas: ['terminals'], done: (r) => `${people(r.count)} will be removed.` })
  const send = t.own && can('terminals.send')
  // punches that were set aside are settled in the Time area
  const fix = screens.find((s) => s.path === 'time/exceptions')
  const removal = d.removals && (
    <Note tone="late">
      <b>{plural(d.removals.people, 'person', 'people')} should not be on this device</b>: {d.removals.names.join(', ')}
      {d.removals.people > d.removals.names.length && ` and ${count(d.removals.people - d.removals.names.length)} more`}. They have left, are blocked or belong to another unit. {d.removals.fresh ? 'Nobody has confirmed the people on this device yet, so' : 'Because they are many,'} FaceMarQ asks before it removes them. Nobody is removed until you answer.
      {send && (
        <span className="row wrap tm-answers">
          <Button size="sm" disabled={at.text('place') === 'Extra'} onClick={() => at.set({ tab: 'people', place: 'Extra' })}>
            See who
          </Button>
          <Button
            size="sm"
            kind="danger"
            busy={removals.isPending}
            onClick={async () => {
              // the list may grow while the question is open; only these were asked about
              const { employees } = d.removals!
              if (await confirm({ title: `Remove ${people(d.removals!.people)} from ${t.name}?`, body: 'They can no longer punch at this device. They stay in FaceMarQ with all their punches.', action: `Remove ${people(d.removals!.people)}`, danger: true })) removals.mutate(employees)
            }}
          >
            Remove
          </Button>
        </span>
      )}
    </Note>
  )
  if (removalsOnly) return removal
  return (
    <>
      {!t.own && <Note>This device belongs to {t.unit}. You see it because people of your units punch there.</Note>}
      {t.state === 'Offline' && (
        <Note tone="absent">
          <b>No contact since {moment(t.lastSeen)}.</b> Check its power and network. Punches stay on the device and arrive when it is back.
          {t.contact && ` Contact: ${t.contact}${t.contactPhone ? `, ${t.contactPhone}` : ''}.`}
        </Note>
      )}
      {t.state === 'Never' && t.family !== 'Kiosk' && (
        <Note action={can('terminals.manage') && t.own && <Button size="sm" to={`/devices/install?id=${t.id}`}>Show the settings</Button>}>This device has not called in yet. Enter the server's address and ports on the device.</Note>
      )}
      {clockOff(t) && (
        <Note tone="late" action={send && <Button size="sm" busy={job.isPending} onClick={() => job.mutate({ kind: 'SetClock' })}>Set clock</Button>}>
          <b>The clock is {clockWords(t.clockOffset)}.</b> {clockWrong(t) ? 'Its punches are kept aside until someone checks them.' : 'Its punches count with this wrong time.'}
        </Note>
      )}
      {d.waitingPunches > 0 && (
        <Note tone="late" action={fix && can(...(fix.needs ?? [])) && <Button size="sm" to={`/${fix.path}`}>Check them</Button>}>
          {plural(d.waitingPunches, 'punch', 'punches')} from this device could not be counted: the clock was wrong or the person is not known.
        </Note>
      )}
      {removal}
    </>
  )
}

/* ----------------------------------------------------------------- overview */

function Overview({ d }: { d: TerminalDetail }) {
  const t = d.terminal
  const m = d.memory
  const device = t.family !== 'Kiosk'
  const room = (used: number | null, limit: number | null, label: string) =>
    used == null ? null : (
      <span className="tm-room">
        <span className="num">
          {count(used)}
          {limit ? ` of ${count(limit)}` : ''}
        </span>
        {limit ? <Meter value={used} max={limit} label={label} tone={used / limit > 0.9 ? 'late' : 'ok'} /> : null}
      </span>
    )
  return (
    <>
      <div className="grid" style={{ '--min': '150px' } as CSSProperties}>
        <Panel><Stat label="Punches today" value={t.punchesToday} detail={t.lastPunchAt ? `Last at ${local(t.lastPunchAt)}` : 'None yet'} /></Panel>
        <Panel><Stat label={device ? 'People on it' : 'People who may punch'} value={t.people} detail={t.noFace ? `${count(t.noFace)} without a face` : 'All with a face'} tone={t.noFace ? 'late' : undefined} /></Panel>
        {device && <Panel><Stat label="Open jobs" value={t.openJobs} detail={t.failedJobs ? `${count(t.failedJobs)} failed lately` : 'None failed lately'} tone={t.failedJobs ? 'absent' : undefined} /></Panel>}
        {device && <Panel><Stat label="Clock" value={clockWords(t.clockOffset)} detail={m.readAt ? `Read ${moment(m.readAt)}` : 'Read at the first contact'} tone={clockOff(t) ? 'late' : undefined} /></Panel>}
      </div>
      <div className="split">
        <Panel title="The device">
          <DefList
            rows={[
              ['Unit', t.unit],
              ['Also for', d.alsoUnits.map((u) => u.name).join(', ')],
              ['Sharing groups', d.sharedWith.join(', ')],
              ['Used for', modes.find((x) => x.value === t.mode)?.label],
              ['Kind', families[t.family].label],
              ['Model', t.model],
              ['Serial number', <span className="num">{t.serial}</span>],
              ['Contact', t.contact && `${t.contact}${t.contactPhone ? `, ${t.contactPhone}` : ''}`],
            ]}
          />
        </Panel>
        <Panel title={device ? 'What it says about itself' : 'Connection'} sub={device ? (m.readAt ? `Read ${moment(m.readAt)}` : 'Not read yet') : undefined}>
          <DefList
            rows={[
              device && ['Faces', room(m.faces, m.faceLimit, 'Faces')],
              device && ['Punches in memory', room(m.records, m.recordLimit, 'Punches in memory')],
              device && ['Managers', m.managers == null ? null : m.managers === 0 ? 'None: anyone can open its menu' : count(m.managers)],
              device && ['Numbers nobody has', m.strangers == null ? null : m.strangers === 0 ? 'None' : `${count(m.strangers)}, enrolled on the device only`],
              device && ['Firmware', m.firmware],
              ['Address', d.address && <span className="num">{d.address}</span>],
              ['Last contact', moment(t.lastSeen)],
              ['Installed', moment(d.createdAt)],
            ]}
          />
        </Panel>
      </div>
    </>
  )
}

/* ------------------------------------------------------------------- people */

function People({ d }: { d: TerminalDetail }) {
  const t = d.terminal
  const at = useAddress()
  const { can } = useSession()
  const [q, setQ] = useSlow(at.text('q'), (v) => at.set({ q: v }))
  const place = (at.text('place') || null) as PlaceOnTerminal | null
  const list = useApi<TerminalPeoplePage>(`terminals/${t.id}/people`, { q: at.text('q'), place, page: at.page || null })
  const [picked, setPicked] = useState<Set<string | number>>(new Set())
  const clear = () => setPicked(new Set())
  useEffect(clear, [place, at.page])
  const send = usePeopleOn<SendResult>(t.id, 'send', sentWords, clear)
  const remove = usePeopleOn<SendResult>(t.id, 'remove', (r) => (r.jobs ? `${people(r.jobs)} will be removed.` : 'Nothing had to be removed.'), clear)
  const keep = usePeopleOn<Changed>(t.id, 'keep', (r) => `${people(r.count)} will stay on this device.`, clear)
  const enrol = usePeopleOn<Changed>(t.id, 'enrol', () => 'Ask the person to stand in front of the device. It takes the face as soon as it calls in.', clear)
  const change = t.own && t.state !== 'Retired' && t.family !== 'Kiosk' && can('terminals.send')
  const ids = [...picked].map(Number)
  const askRemove = async (list: number[], name?: string) => {
    if (await confirm({ title: `Remove ${name ?? people(list.length)} from ${t.name}?`, body: 'They can no longer punch here. They stay in FaceMarQ with all their punches, and are not sent here again by themselves.', action: `Remove ${list.length === 1 ? 'person' : people(list.length)}`, danger: true })) remove.mutate(list)
  }
  const counts = list.data?.counts ?? {}
  const all = Object.values(counts).reduce((a, b) => a + b, 0)
  return (
    <>
      <div className="tm-places" role="group" aria-label="Which people">
        <button type="button" aria-pressed={!place} onClick={() => at.set({ place: null })}>
          All <b className="num">{count(all)}</b>
        </button>
        {(Object.keys(places) as PlaceOnTerminal[]).filter((p) => counts[p] || p === place).map((p) => (
          <button key={p} type="button" aria-pressed={place === p} onClick={() => at.set({ place: place === p ? null : p })} title={places[p].why}>
            <span className="dot" data-tone={places[p].tone} /> {places[p].label} <b className="num">{count(counts[p] ?? 0)}</b>
          </button>
        ))}
      </div>
      <div className="filters tm-filters">
        <Search value={q} onChange={setQ} placeholder="Name or number" />
        {place && <span className="muted sm">{places[place].why}</span>}
        <span className="spacer" />
        {change && <Button icon="user-plus" to={`/devices/send?terminals=${t.id}`}>Send more people</Button>}
      </div>
      {list.error && !list.data ? (
        <Retry error={list.error} again={() => void list.refetch()} />
      ) : (
        <Panel flush className="tm-rows tm-h204" foot={(list.data?.total ?? 0) > 100 ? <Pager page={at.page} total={list.data!.total} onPage={(page) => at.set({ page })} /> : undefined}>
          <Table<TerminalPersonRow>
            rows={list.data?.rows}
            rowKey={(p) => p.employeeId}
            loading={!list.data}
            stale={list.isPlaceholderData}
            selected={change ? picked : undefined}
            onSelect={change ? setPicked : undefined}
            empty={<Empty icon="users-three" title={q || place ? 'Nobody matches' : 'Nobody is on this device yet'}>{!q && !place && t.family !== 'Kiosk' && 'After the first contact FaceMarQ sends everyone of its unit by itself.'}</Empty>}
            columns={[
              { key: 'name', head: 'Name', phone: 'title', cell: (p) => <Person name={p.name} sub={p.empNo} src={file(p.photoId)} /> },
              { key: 'unit', head: 'Unit', cell: (p) => <span className="tm-two"><span>{p.unit}</span>{p.department && <small>{p.department}</small>}</span> },
              { key: 'no', head: 'Number here', align: 'right', cell: (p) => <span className="num">{p.deviceNo ?? '–'}</span> },
              {
                key: 'place', head: 'State',
                cell: (p) => (
                  <Pill tone={places[p.place].tone} icon={places[p.place].icon} title={places[p.place].why}>
                    {places[p.place].label}
                  </Pill>
                ),
              },
              {
                key: 'face', head: 'Face', width: '24%',
                cell: (p) => (
                  <span className="tm-two tm-wrap">
                    <span>{p.problem ?? (p.hasFace ? (p.faceReady || t.family === 'Kiosk' ? 'Here and stored' : 'Here, not stored in FaceMarQ') : p.faceReady ? 'Stored, not here' : 'None yet')}</span>
                    {p.byHand && <small>Sent by hand</small>}
                  </span>
                ),
              },
              change && {
                key: 'do', head: '', align: 'right', width: 60, phone: 'end',
                cell: (p) => (
                  <Menu
                    trigger={<IconButton icon="dots-three" label={`Actions for ${p.name}`} size="sm" />}
                    items={[
                      { label: 'Send again', icon: 'paper-plane-tilt', hidden: p.place === 'Extra', onSelect: () => send.mutate([p.employeeId]) },
                      { label: 'Keep here', icon: 'push-pin', hidden: p.place !== 'Extra', onSelect: () => keep.mutate([p.employeeId]) },
                      { label: 'Take face at the device', icon: 'camera', hidden: p.place === 'Extra' || p.place === 'LeftOut', onSelect: () => enrol.mutate([p.employeeId]) },
                      { label: 'Remove from this device', icon: 'user-minus', danger: true, hidden: p.place === 'LeftOut' || p.place === 'Removing', onSelect: () => void askRemove([p.employeeId], p.name) },
                    ]}
                  />
                ),
              },
            ]}
          />
        </Panel>
      )}
      {change && (
        <BulkBar selected={picked} noun={picked.size === 1 ? 'person' : 'people'} onClear={clear}>
          {place === 'Extra' && (
            <Button kind="quiet" icon="push-pin" busy={keep.isPending} onClick={() => keep.mutate(ids)}>
              Keep here
            </Button>
          )}
          <Button kind="danger-quiet" icon="user-minus" busy={remove.isPending} onClick={() => void askRemove(ids)}>
            Remove
          </Button>
          <Button kind="primary" icon="paper-plane-tilt" busy={send.isPending} onClick={() => send.mutate(ids)}>
            Send again
          </Button>
        </BulkBar>
      )}
    </>
  )
}

/* --------------------------------------------------------- jobs and punches */

function TerminalJobs({ id }: { id: number }) {
  const at = useAddress()
  const state = at.text('state')
  const jobs = useApi<TerminalJobsPage>('terminals/jobs', { terminal: id, state, page: at.page || null }, { every: 15_000 })
  return (
    <JobTable
      one
      bar={
        <div className="tm-places" role="group" aria-label="State">
          {([['', 'All', undefined], ['open', 'Open', jobs.data?.open], ['Failed', 'Failed', jobs.data?.failed], ['Done', 'Done', undefined], ['Cancelled', 'Cancelled', undefined]] as const).map(([v, label, n]) => (
            <button key={v} type="button" aria-pressed={state === v} onClick={() => at.set({ state: v })}>
              {label} {n != null && <b className="num">{count(n)}</b>}
            </button>
          ))}
        </div>
      }
      data={jobs.data} stale={jobs.isPlaceholderData} error={jobs.error} again={() => void jobs.refetch()} page={at.page} onPage={(page) => at.set({ page })} empty={state === 'open' ? 'Nothing is waiting' : state === 'Failed' ? 'No job failed' : 'No jobs yet'}
    />
  )
}

function Punches({ d }: { d: TerminalDetail }) {
  const at = useAddress()
  const date = (at.text('date') || today()) as Day
  const list = useApi<{ rows: TerminalPunchRow[]; total: number }>(`terminals/${d.terminal.id}/punches`, { date, page: at.page || null }, { every: 30_000 })
  const [photo, setPhoto] = useState<TerminalPunchRow | null>(null)
  const held = useHeld(at.page > 0 ? undefined : list.data?.rows, date, !list.isPlaceholderData)
  useLive('punch', () => date === today() && at.page === 0 && void list.refetch())
  return (
    <>
      <div className="filters tm-filters">
        <DayStepper value={date} onChange={(v) => at.set({ date: v === today() ? null : v })} />
        <span className="muted num tm-fit">{list.data ? plural(list.data.total, 'punch', 'punches') : '\u00a0'}</span>
        <span className="spacer" />
        <Newer n={held.newer} one="punch" more="punches" onShow={held.show} />
      </div>
      {list.error && !list.data ? (
        <Retry error={list.error} again={() => void list.refetch()} />
      ) : (
        <Panel flush className="tm-rows tm-h169" foot={(list.data?.total ?? 0) > 100 ? <Pager page={at.page} total={list.data!.total} onPage={(page) => at.set({ page })} /> : undefined}>
          <Table<TerminalPunchRow>
            rows={held.rows ?? list.data?.rows}
            rowKey={(p) => p.id}
            loading={!list.data}
            stale={list.isPlaceholderData}
            empty={<Empty icon="clock" title={date === today() ? 'No punches yet today' : 'No punches on this day'} />}
            columns={[
              { key: 'time', head: 'Time', width: 110, phone: 'end', cell: (p) => <b className="num">{p.at.slice(11, 19)}</b> },
              { key: 'name', head: 'Name', phone: 'title', cell: (p) => <Person name={p.name} sub={p.empNo} src={file(p.personPhotoId)} /> },
              { key: 'dir', head: 'Direction', cell: (p) => (p.direction === 'None' ? <span className="faint">Not known</span> : p.direction) },
              { key: 'received', head: 'Received', cell: (p) => <span className="num">{moment(p.receivedAt, true)}</span> },
              {
                key: 'photo', head: 'Picture', width: 90,
                cell: (p) =>
                  p.photoId ? (
                    <button type="button" className="tm-photo" onClick={() => setPhoto(p)} aria-label={`Picture of ${p.name}`}>
                      <Avatar name={p.name} src={file(p.photoId)} size={36} />
                    </button>
                  ) : (
                    <span className="faint">None</span>
                  ),
              },
            ]}
          />
        </Panel>
      )}
      <Dialog open={!!photo} onClose={() => setPhoto(null)} title={photo?.name} sub={photo && `${local(photo.at)} at ${d.terminal.name}`} width={440}>
        {photo && <Picture src={file(photo.photoId)!} name={photo.name} />}
      </Dialog>
    </>
  )
}

function Picture({ src, name }: { src: string; name: string }) {
  const [bad, setBad] = useState(false)
  return bad ? <Empty icon="warning-circle" title="This picture cannot be shown">The device sent a file that is not a complete picture.</Empty> : <img className="tm-picture" src={src} alt={`Taken when ${name} punched`} onError={() => setBad(true)} />
}

/* ----------------------------------------------------------------- settings */

function Settings({ d }: { d: TerminalDetail }) {
  const t = d.terminal
  const go = useNavigate()
  const start: Draft = { ...emptyDraft, name: t.name, unitId: t.unitId, contactId: d.contactId, mode: t.mode, model: t.model ?? '', alsoUnits: d.alsoUnits.map((u) => u.id) }
  const [draft, setDraft] = useState<Draft>(start)
  const [saved, setSaved] = useState(JSON.stringify(start))
  const dirty = JSON.stringify(draft) !== saved
  useUnsaved(dirty)
  const [replacing, setReplacing] = useState(false)
  const save = useSend((x: Draft) => call('PUT', `terminals/${t.id}`, x satisfies TerminalInput), { areas: ['terminals', 'choices'], done: 'Saved.', after: (_, x) => setSaved(JSON.stringify(x)) })
  const retire = useSend(() => call('POST', `terminals/${t.id}/retire`), { areas: ['terminals', 'choices'], done: `${t.name} is retired.`, after: () => go('/devices') })
  const restore = useSend(() => call('POST', `terminals/${t.id}/restore`), { areas: ['terminals', 'choices'], done: `${t.name} is in use again.` })
  if (t.state === 'Retired')
    return (
      <Panel title="This device is retired">
        <div className="stack">
          <p className="muted">It is refused when it calls in and gets no data. Its punches are kept.</p>
          <div className="row">
            <Button icon="arrow-counter-clockwise" busy={restore.isPending} onClick={() => restore.mutate()}>
              Bring it back
            </Button>
          </div>
        </div>
      </Panel>
    )
  return (
    <>
      <form
        noValidate
        onSubmit={(e) => {
          e.preventDefault()
          save.mutate(draft)
        }}
      >
        <Panel
          title="Name and place"
          foot={
            <div className="row end grow">
              {dirty && <Button onClick={() => (setDraft(JSON.parse(saved)), save.reset())}>Undo changes</Button>}
              <Button kind="primary" submit disabled={!dirty} busy={save.isPending}>
                Save
              </Button>
            </div>
          }
        >
          <PlaceFields value={draft} onChange={setDraft} error={save.error} />
        </Panel>
      </form>
      <Panel title="When the device changes">
        <div className="tm-acts">
          {t.family !== 'Kiosk' && (
            <div>
              <div>
                <b>CPU ID and ports</b>
                <p className="muted sm">What is set on the device so that it finds this server.</p>
              </div>
              <Button icon="plugs" to={`/devices/install?id=${t.id}`}>
                Show
              </Button>
            </div>
          )}
          {t.family !== 'Kiosk' && (
            <div>
              <div>
                <b>Replace a broken device</b>
                <p className="muted sm">The new device takes over name, unit, people and settings. The old one is refused from then on.</p>
              </div>
              <Button icon="swap" onClick={() => setReplacing(true)}>
                Replace
              </Button>
            </div>
          )}
          <div>
            <div>
              <b>Retire this device</b>
              <p className="muted sm">For a device that is taken down. It is refused and gets no data; its punches stay in every report. It can be brought back.</p>
            </div>
            <Button
              kind="danger-quiet"
              icon="archive"
              busy={retire.isPending}
              onClick={async () => {
                if (await confirm({ title: `Retire ${t.name}?`, body: `${t.openJobs ? `${plural(t.openJobs, 'open job')} will be cancelled. ` : ''}People can no longer punch there. Read its last punches first if it still holds some.`, action: 'Retire device', danger: true })) retire.mutate()
              }}
            >
              Retire
            </Button>
          </div>
        </div>
      </Panel>
      <Replace d={d} open={replacing} onClose={() => setReplacing(false)} />
    </>
  )
}

function Replace({ d, open, onClose }: { d: TerminalDetail; open: boolean; onClose: () => void }) {
  const t = d.terminal
  const go = useNavigate()
  const unknown = useApi<TerminalList>('terminals').data?.unknown ?? []
  const [serial, setSerial] = useState('')
  const [family, setFamily] = useState<TerminalFamily>(t.family)
  const [model, setModel] = useState(t.model ?? '')
  const replace = useSend(() => call('POST', `terminals/${t.id}/replace`, { serial: serial.trim(), family, model } satisfies ReplaceInput), { areas: ['terminals'], done: 'Replaced. Now connect the new device.', after: () => go(`/devices/install?id=${t.id}`) })
  return (
    <Dialog
      open={open}
      onClose={onClose}
      title={`Replace ${t.name}`}
      sub="Everyone on the old device is sent to the new one by itself after its first contact."
      dirty={!!serial}
      onSubmit={() => replace.mutate()}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button kind="primary" submit busy={replace.isPending}>
            Replace device
          </Button>
        </>
      }
    >
      <div className="stack">
        {unknown.length > 0 && <Combobox label="Devices that are calling in" optional clearable options={unknown.map((u) => ({ value: u.serial, label: u.serial, hint: `${families[u.family].label}, ${moment(u.lastSeen)}` }))} value={unknown.some((u) => u.serial === serial) ? serial : null} onChange={(s) => (setSerial(s ?? ''), setFamily(unknown.find((u) => u.serial === s)?.family ?? family))} placeholder="Choose, or type the number below" />}
        <TextField label="Serial number of the new device" value={serial} onChange={setSerial} placeholder="Digits as shown on the device" error={fieldError(replace.error, 'serial')} autoFocus autoComplete="off" />
        <SelectField label="Kind" value={family} onChange={setFamily} options={(['Fa', 'Vf'] as const).map((f) => ({ value: f, label: families[f].label }))} error={fieldError(replace.error, 'family')} hint={family !== t.family ? 'Another kind needs other faces: those stored for the old kind cannot be sent to it.' : undefined} />
        <TextField label="Model" optional value={model} onChange={setModel} maxLength={60} />
      </div>
    </Dialog>
  )
}
