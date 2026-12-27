import { useMemo } from 'react'
import { useNavigate } from 'react-router'
import type { TerminalList, TerminalRow, UnknownRow } from '@/api/terminals'
import { call, useApi, useSend } from '@/app/api'
import { useSession } from '@/app/session'
import { Button, type Column, Combobox, Empty, Icon, IconButton, Page, Panel, Search, Segmented, Skeleton, Table, confirm, count } from '@/ui'
import { LinkOff, Retry, State, useAddress, useFresh, useSlow } from './parts'
import { clockWords, clockWrong, families, familyShort, local, moment, plural, since } from './words'

type Show = 'all' | 'attention' | 'offline' | 'retired'
const attention = (t: TerminalRow) => t.state === 'Offline' || clockWrong(t) || t.failedJobs > 0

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
  const picks: Record<Show, (t: TerminalRow) => boolean> = { all: (t) => t.state !== 'Retired', attention: (t) => t.state !== 'Retired' && attention(t), offline: (t) => t.state === 'Offline' || t.state === 'Never', retired: (t) => t.state === 'Retired' }
  const found = all?.filter(matches)
  const rows = found?.filter(picks[show])
  const number = (s: Show) => found?.filter(picks[s]).length
  const online = used?.filter((t) => t.state === 'Online').length ?? 0

  return (
    <Page
      title="Terminals"
      lead={used && (used.length ? `${online} of ${used.length} online. ${plural(used.reduce((n, t) => n + t.punchesToday, 0), 'punch', 'punches')} today.` : 'The devices at your gates where people punch.')}
      actions={
        can('terminals.manage') && (
          <Button kind="primary" icon="plus" to="/terminals/install">
            Install a terminal
          </Button>
        )
      }
    >
      <LinkOff link={list.data?.link} />
      {list.data?.unknown.map((u) => <Unknown key={u.serial} u={u} />)}
      {list.error && !list.data && <Retry error={list.error} again={() => void list.refetch()} />}
      {all?.length === 0 ? (
        <Panel>
          <Empty icon="device-tablet" title="No terminals yet" action={can('terminals.manage') && <Button kind="primary" icon="plus" to="/terminals/install">Install a terminal</Button>}>
            Install the first one, or turn any tablet, phone or PC with a camera into a terminal.
          </Empty>
        </Panel>
      ) : (
        <>
          <div className="filters tm-filters">
            <Search value={q} onChange={setQ} placeholder="Name, serial number or unit" />
            {units.length > 1 && <Combobox aria-label="Unit" options={units} value={unit} onChange={(v) => at.set({ unit: v })} placeholder="All units" clearable size="sm" />}
            <div className="tm-seg">
            <Segmented<Show>
              label="Which terminals"
              value={show}
              onChange={(v) => at.set({ show: v === 'all' ? null : v })}
              options={[
                { value: 'all', label: 'In use', count: number('all') },
                { value: 'attention', label: 'Need attention', count: number('attention') },
                { value: 'offline', label: 'Offline', count: number('offline') },
                ...(all?.some((t) => t.state === 'Retired') ? [{ value: 'retired' as const, label: 'Retired', count: number('retired') }] : []),
              ]}
            />
            </div>
            <span className="spacer" />
            <span className="tm-desk">
              <IconButton icon={table ? 'squares-four' : 'table'} label={table ? 'Show as cards' : 'Show as a table'} onClick={() => at.set({ view: table ? null : 'table' })} />
            </span>
          </div>
          {!rows ? (
            !list.error && <div className="tm-cards">{[1, 2, 3, 4].map((i) => <Skeleton key={i} h={218} r={14} />)}</div>
          ) : rows.length === 0 ? (
            <Panel>
              <Empty icon={show === 'attention' || show === 'offline' ? 'check-circle' : 'magnifying-glass'} title={words || unit ? 'No terminal matches' : show === 'attention' ? 'Nothing needs attention' : show === 'offline' ? 'Every terminal is in contact' : 'Nothing here'} action={(words || unit) && <Button onClick={() => at.set({ q: null, unit: null, show: null })}>Clear filters</Button>} />
            </Panel>
          ) : table ? (
            <Panel flush>
              <Table rows={rows} columns={columns} rowKey={(t) => t.id} onRow={(t) => go(`/terminals/${t.id}`)} />
            </Panel>
          ) : (
            <div className="tm-cards">
              {rows.map((t) => (
                <Card key={t.id} t={t} onOpen={() => go(`/terminals/${t.id}`)} />
              ))}
            </div>
          )}
        </>
      )}
    </Page>
  )
}

const Clock = ({ t }: { t: TerminalRow }) => <span className={clockWrong(t) ? 'tm-warn' : undefined}>{t.family === 'Kiosk' ? 'Right' : clockWords(t.clockOffset)}</span>
const Jobs = ({ t }: { t: TerminalRow }) => (t.failedJobs ? <span className="tm-warn">{t.openJobs ? `${count(t.openJobs)} open, ` : ''}{count(t.failedJobs)} failed</span> : <>{t.openJobs ? `${count(t.openJobs)} open` : 'None open'}</>)

const columns: Column<TerminalRow>[] = [
  {
    key: 'name', head: 'Terminal', phone: 'title', sortBy: (t) => t.name,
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
  return (
    <button type="button" className="tm-card" data-off={t.state === 'Offline' || undefined} onClick={onOpen}>
      <span className="row between" style={{ alignItems: 'flex-start' }}>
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
            {t.noFace > 0 && <small> {count(t.noFace)} without face</small>}
          </dd>
        </div>
        <div>
          <dt>{t.family === 'Kiosk' ? 'Clock' : 'Jobs'}</dt>
          <dd>{t.family === 'Kiosk' ? 'Right' : <Jobs t={t} />}</dd>
        </div>
      </dl>
      {clockWrong(t) && (
        <span className="tm-line" data-tone="late">
          <Icon name="warning" size={17} fill /> Clock is {clockWords(t.clockOffset)}
        </span>
      )}
      {t.missing > 0 && (
        <span className="tm-line" data-tone="miss">
          <Icon name="warning-circle" size={17} fill /> {plural(t.missing, 'person is', 'people are')} missing
        </span>
      )}
      {t.state === 'Offline' && t.contact && (
        <span className="tm-line">
          <Icon name="phone" size={17} /> {t.contact}
          {t.contactPhone && `, ${t.contactPhone}`}
        </span>
      )}
    </button>
  )
}

function Unknown({ u }: { u: UnknownRow }) {
  const drop = useSend(() => call('DELETE', `terminals/unknown/${encodeURIComponent(u.serial)}`), { areas: ['terminals'] })
  return (
    <div className="tm-new">
      <Icon name="plugs" size={24} />
      <div className="tm-text">
        <b>A new terminal is calling in</b>
        <div className="muted sm">
          Serial number <span className="num">{u.serial}</span>
          {u.address && <> from <span className="num">{u.address}</span></>}, {families[u.family].label.toLowerCase()}, last heard {moment(u.lastSeen)}. It gets no data until it is installed, and keeps its punches.
        </div>
      </div>
      <span className="row">
        <Button
          kind="quiet"
          busy={drop.isPending}
          onClick={async () => {
            if (await confirm({ title: 'Remove this notice?', body: 'If the terminal calls in again, it shows up here again.', action: 'Remove notice' })) drop.mutate()
          }}
        >
          Dismiss
        </Button>
        <Button kind="primary" to={`/terminals/install?serial=${encodeURIComponent(u.serial)}&family=${u.family}`}>
          Install
        </Button>
      </span>
    </div>
  )
}
