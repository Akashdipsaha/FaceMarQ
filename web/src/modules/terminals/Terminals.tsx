import { useMemo, useRef, useState } from 'react'
import { useNavigate } from 'react-router'
import type { TerminalList, TerminalRow, UnknownRow } from '@/api/terminals'
import { call, useApi, useSend } from '@/app/api'
import { useSession } from '@/app/session'
import { Button, type Column, Combobox, Dialog, Empty, Icon, IconButton, Page, Panel, Search, Segmented, Skeleton, Table, confirm, count } from '@/ui'
import { Heard, LinkOff, Retry, State, useAddress, useFresh, useSlow } from './parts'
import { clockWords, clockOff, families, familyShort, local, moment, needs, plural, since } from './words'

type Show = 'all' | 'attention' | 'offline' | 'retired' | 'new'
const attention = (t: TerminalRow) => t.state === 'Offline' || clockOff(t) || t.failedJobs > 0 || t.extra > 0

export default function Terminals() {
  const at = useAddress()
  const go = useNavigate()
  const { can } = useSession()
  const list = useApi<TerminalList>('terminals', {}, { every: 30_000 })
  useFresh()
  const show = (at.text('show') || 'all') as Show
  const [q, setQ] = useSlow(at.text('q'), (v) => at.set({ q: v }))
  const unit = at.number('unit')
  const table = at.text('view') === 'table'
  const all = list.data?.terminals
  const used = useMemo(() => all?.filter((t) => t.state !== 'Retired'), [all])
  const units = useMemo(() => [...new Map((all ?? []).map((t) => [t.unitId, t.unit]))].map(([value, label]) => ({ value, label })).sort((a, b) => a.label.localeCompare(b.label)), [all])
  const words = q.toLowerCase().trim()
  const matches = (t: TerminalRow) => (!unit || t.unitId === unit) && (!words || `${t.name} ${t.serial} ${t.unit} ${t.model ?? ''} ${t.contact ?? ''}`.toLowerCase().includes(words))
  const picks: Record<Show, (t: TerminalRow) => boolean> = { all: (t) => t.state !== 'Retired', attention: (t) => t.state !== 'Retired' && attention(t), offline: (t) => t.state === 'Offline' || t.state === 'Never', retired: (t) => t.state === 'Retired', new: () => false }
  const found = all?.filter(matches)
  const rows = found?.filter(picks[show])
  const number = (s: Show) => found?.filter(picks[s]).length
  const strangers = list.data?.unknown ?? []
  // the notice is only about those that still call
  const calling = strangers.filter((u) => Date.now() - Date.parse(u.lastSeen) < 86_400_000)
  // the notice is there from the start or not at all; one that calls in later only raises the number beside "New"
  const [calls, setCalls] = useState(false)
  const greeted = useRef<boolean | null>(null)
  if (list.data) greeted.current ??= calling.length > 0
  const online = used?.filter((t) => t.state === 'Online').length ?? 0

  if (!list.data && !list.error)
    return (
      <Page title="Devices" lead="The devices at your gates where people punch.">
        <Skeleton h={38} />
        <div className="tm-cards">{[1, 2, 3, 4, 5, 6].map((i) => <Skeleton key={i} h={284} r={18} />)}</div>
      </Page>
    )
  return (
    <Page
      title="Devices"
      lead={used && (used.length ? `${online} of ${used.length} online. ${plural(used.reduce((n, t) => n + t.punchesToday, 0), 'punch', 'punches')} today.` : 'The devices at your gates where people punch.')}
      actions={
        can('terminals.manage') && (
          <>
            <Button icon="plugs" onClick={() => setCalls(true)}>
              Who is calling
            </Button>
            <Button kind="primary" icon="plus" to="/devices/install">
              Install a device
            </Button>
          </>
        )
      }
    >
      <LinkOff link={list.data?.link} />
      <Dialog open={calls} onClose={() => setCalls(false)} width={680} title="Who is calling" sub="The newest calls that reached FaceMarQ, also those that were not let in" footer={<Button onClick={() => setCalls(false)}>Close</Button>}>
        <Heard />
      </Dialog>
      {list.error && !list.data && <Retry error={list.error} again={() => void list.refetch()} />}
      {all?.length === 0 && !strangers.length ? (
        <Panel>
          <Empty icon="device-tablet" title="No devices yet" action={can('terminals.manage') && <Button kind="primary" icon="plus" to="/devices/install">Install a device</Button>}>
            Install the first one, or turn any tablet, phone or PC with a camera into a kiosk.
          </Empty>
        </Panel>
      ) : (
        <>
          <div className="filters tm-filters">
            <Search value={q} onChange={setQ} placeholder="Name, serial number or unit" />
            {units.length > 1 && <Combobox aria-label="Unit" options={units} value={unit} onChange={(v) => at.set({ unit: v })} placeholder="All units" clearable size="sm" />}
            <div className="tm-seg">
              <Segmented<Show>
                label="Which devices"
                value={show}
                onChange={(v) => at.set({ show: v === 'all' ? null : v })}
                options={[
                  { value: 'all', label: 'In use', count: number('all') },
                  { value: 'attention', label: 'Need attention', count: number('attention') },
                  { value: 'offline', label: 'Offline', count: number('offline') },
                  ...(all?.some((t) => t.state === 'Retired') ? [{ value: 'retired' as const, label: 'Retired', count: number('retired') }] : []),
                  ...(strangers.length || show === 'new' ? [{ value: 'new' as const, label: 'New', count: strangers.length }] : []),
                ]}
              />
            </div>
            <span className="spacer" />
            <span className="tm-desk">
              <IconButton icon={table ? 'squares-four' : 'table'} label={table ? 'Show as cards' : 'Show as a table'} onClick={() => at.set({ view: table ? null : 'table' })} />
            </span>
          </div>
          {greeted.current && show !== 'new' && calling.length > 0 && <Waiting list={calling} onShow={() => at.set({ show: 'new' })} />}
          {!rows ? null : show === 'new' ? (
            <Strangers list={strangers} />
          ) : rows.length === 0 ? (
            <Panel>
              <Empty icon={show === 'attention' || show === 'offline' ? 'check-circle' : 'magnifying-glass'} title={words || unit ? 'No device matches' : show === 'attention' ? 'Nothing needs attention' : show === 'offline' ? 'Every device is in contact' : 'Nothing here'} action={(words || unit) && <Button onClick={() => at.set({ q: null, unit: null, show: null })}>Clear filters</Button>} />
            </Panel>
          ) : table ? (
            <Panel flush>
              <Table rows={rows} columns={columns} rowKey={(t) => t.id} onRow={(t) => go(`/devices/${t.id}`)} />
            </Panel>
          ) : (
            <div className="tm-cards">
              {rows.map((t) => (
                <Card key={t.id} t={t} onOpen={() => go(`/devices/${t.id}`)} />
              ))}
            </div>
          )}
        </>
      )}
    </Page>
  )
}

const Clock = ({ t }: { t: TerminalRow }) => <span className={clockOff(t) ? 'tm-warn' : undefined}>{t.family === 'Kiosk' ? 'From the server' : clockWords(t.clockOffset)}</span>
const Jobs = ({ t }: { t: TerminalRow }) => (t.failedJobs ? <span className="tm-warn">{t.openJobs ? `${count(t.openJobs)} open, ` : ''}{count(t.failedJobs)} failed</span> : <>{t.openJobs ? `${count(t.openJobs)} open` : 'None open'}</>)

const columns: Column<TerminalRow>[] = [
  {
    key: 'name', head: 'Device', phone: 'title', sortBy: (t) => t.name,
    cell: (t) => (
      <span className="tm-two">
        <b>{t.name}</b>
        <small className="num">{t.serial}</small>
      </span>
    ),
  },
  { key: 'unit', head: 'Unit', sortBy: (t) => t.unit, cell: (t) => t.unit },
  { key: 'state', head: 'State', phone: 'end', sortBy: (t) => t.state, cell: (t) => <State t={t} /> },
  { key: 'since', head: 'Last contact', sortBy: (t) => t.lastSeen, cell: (t) => moment(t.lastSeen) },
  { key: 'punch', head: 'Last punch', sortBy: (t) => t.lastPunchAt, cell: (t) => local(t.lastPunchAt) },
  { key: 'today', head: 'Today', label: 'Punches today', align: 'right', sortBy: (t) => t.punchesToday, cell: (t) => count(t.punchesToday) },
  { key: 'people', head: 'People', align: 'right', sortBy: (t) => t.people, cell: (t) => count(t.people) },
  { key: 'jobs', head: 'Jobs', sortBy: (t) => t.openJobs, cell: (t) => <Jobs t={t} /> },
  { key: 'clock', head: 'Clock', sortBy: (t) => Math.abs(t.clockOffset ?? 0), cell: (t) => <Clock t={t} /> },
]

function Card({ t, onOpen }: { t: TerminalRow; onOpen: () => void }) {
  // always one line, so that cards keep their size when something changes
  const need = needs(t)
  return (
    <button type="button" className="tm-card" data-off={t.state === 'Offline' || undefined} data-idle={t.state === 'Never' || t.state === 'Retired' || undefined} onClick={onOpen}>
      <span className="tm-top" data-area="terminals">
        <span className="sign" aria-hidden>
          <Icon name={t.family === 'Kiosk' ? 'user-focus' : 'scan-smiley'} size={25} fill />
        </span>
        <span className="tm-two">
          <b className="tm-name">{t.name}</b>
          <small>
            {t.unit} · {familyShort[t.family]}
            {t.model ? ` · ${t.model}` : ''}
          </small>
        </span>
        <State t={t} />
      </span>
      <small className="tm-since">{since(t)}</small>
      <dl className="tm-facts">
        <div>
          <dt>Punches today</dt>
          <dd className="num">{count(t.punchesToday)}</dd>
        </div>
        <div>
          <dt>Last punch</dt>
          <dd className="num">{local(t.lastPunchAt)}</dd>
        </div>
        <div>
          <dt>{t.family === 'Kiosk' ? 'People who may punch' : 'People on it'}</dt>
          <dd className="num">
            {count(t.people)}
            <small>{t.noFace > 0 ? `${count(t.noFace)} without a face` : t.people > 0 ? 'All with a face' : 'Nobody yet'}</small>
          </dd>
        </div>
        <div>
          <dt>{t.family === 'Kiosk' ? 'Clock' : 'Jobs'}</dt>
          <dd>
            {t.family === 'Kiosk' ? 'From the server' : <Jobs t={t} />}
            {t.family !== 'Kiosk' && <small>Clock: {clockWords(t.clockOffset).toLowerCase()}</small>}
          </dd>
        </div>
      </dl>
      <span className="tm-line" data-tone={need?.tone} data-plain={(need && !need.tone) || undefined}>
        <Icon name={need?.icon ?? 'check-circle'} size={17} fill={need?.icon !== 'phone'} />
        <span className="tm-clip" title={need?.text}>{need?.text ?? 'Everything in order'}</span>
      </span>
    </button>
  )
}

/** Devices nobody has installed yet, in one line, however many there are. */
function Waiting({ list, onShow }: { list: UnknownRow[]; onShow: () => void }) {
  const [one] = list
  return (
    <div className="tm-new">
      <Icon name="plugs" size={24} />
      <div className="tm-text">
        <b>{list.length === 1 ? 'A new device is calling in' : `${count(list.length)} new devices are calling in`}</b>
        <div className="muted sm">
          {list.length === 1 && <>Serial number <span className="num">{one!.serial}</span>. </>}
          {list.length === 1 ? 'It gets no data until it is installed, and keeps its punches.' : 'They get no data until they are installed, and keep their punches.'}
        </div>
      </div>
      {list.length === 1 ? (
        <span className="row">
          <Dismiss u={one!} />
          <InstallThis u={one!} kind="primary" />
        </span>
      ) : (
        <Button kind="primary" onClick={onShow}>
          Show them
        </Button>
      )}
    </div>
  )
}

function Strangers({ list }: { list: UnknownRow[] }) {
  return (
    <Panel flush>
      <Table
        rows={list}
        rowKey={(u) => u.serial}
        empty={<Empty icon="plugs" title="No new device is calling in">Enter this server's address on a device and it shows up here, even before it is installed.</Empty>}
        columns={[
          { key: 'serial', head: 'Serial number', phone: 'title', cell: (u) => <b className="num">{u.serial}</b> },
          { key: 'kind', head: 'Kind', cell: (u) => families[u.family].label },
          { key: 'address', head: 'Calls from', cell: (u) => <span className="num">{u.address ?? '–'}</span> },
          { key: 'first', head: 'First heard', cell: (u) => <span className="num">{moment(u.firstSeen)}</span> },
          { key: 'last', head: 'Last heard', cell: (u) => <span className="num">{moment(u.lastSeen)}</span> },
          {
            key: 'do', head: '', align: 'right',
            cell: (u) => (
              <span className="row end">
                <Dismiss u={u} size="sm" />
                <InstallThis u={u} size="sm" />
              </span>
            ),
          },
        ]}
      />
    </Panel>
  )
}

const InstallThis = ({ u, size, kind }: { u: UnknownRow; size?: 'sm'; kind?: 'primary' }) => (
  <Button kind={kind ?? 'tint'} size={size} to={`/devices/install?serial=${encodeURIComponent(u.serial)}&family=${u.family}`}>
    Install
  </Button>
)

function Dismiss({ u, size }: { u: UnknownRow; size?: 'sm' }) {
  const drop = useSend(() => call('DELETE', `terminals/unknown/${encodeURIComponent(u.serial)}`), { areas: ['terminals'] })
  return (
    <Button
      kind="quiet"
      size={size}
      busy={drop.isPending}
      onClick={async () => {
        if (await confirm({ title: 'Remove this notice?', body: `If device ${u.serial} calls in again, it shows up here again.`, action: 'Remove notice' })) drop.mutate()
      }}
    >
      Dismiss
    </Button>
  )
}
