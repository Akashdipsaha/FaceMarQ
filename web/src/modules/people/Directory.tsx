import { useEffect, useMemo, useState } from 'react'
import { useLocation, useNavigate } from 'react-router'
import type { PeopleSummary, PersonRow } from '@/api/people'
import type { Choices } from '@/api/platform'
import { call, file, url, useApi, useSend } from '@/app/api'
import { useListChoices } from '@/app/focus'
import { useSession } from '@/app/session'
import { firstOf, monthOf, showDay, today } from '@/lib/dates'
import { Avatar, BulkBar, Button, Checkbox, type Column, Combobox, Dialog, Drawer, Empty, IconButton, Menu, Page, Panel, Person, Pill, Popover, Search, Segmented, SelectField, Skeleton, Switch, Table, count } from '@/ui'
import { BlockDialog, GroupDialog, LeaveDialog, MoveDialog, ReturnDialog, RuleDrawer, type Target } from './dialogs'
import { type Filters, type FilterPatch, useFilters } from './filters'
import './people.css'
import { age, documents, itemOptions, paneHeight, people, ruleWords, restWords, stateOf, unitOptions, untilWords, whenWords } from './words'

type Change = (p: FilterPatch) => void

const columns: (Column<PersonRow> & { name: string; fixed?: boolean })[] = [
  { key: 'name', name: 'Name', fixed: true, head: 'Name', width: 250, sortBy: () => 0, phone: 'title', cell: (p) => <Person name={p.name} sub={p.empNo} src={file(p.photoId)} /> },
  {
    key: 'unit',
    name: 'Unit',
    head: 'Unit',
    width: 170,
    sortBy: () => 0,
    cell: (p) => (
      <span className="two">
        <span>{p.unit}</span>
        {p.movesOn && (
          <small>
            To {p.movesTo} on {showDay(p.movesOn, 'short')}
          </small>
        )}
      </span>
    ),
  },
  { key: 'department', name: 'Department', head: 'Department', sortBy: () => 0, cell: (p) => p.department ?? <Dash /> },
  { key: 'designation', name: 'Designation', head: 'Designation', sortBy: () => 0, cell: (p) => p.designation ?? <Dash /> },
  { key: 'grade', name: 'Grade', head: 'Grade', sortBy: () => 0, cell: (p) => p.grade ?? <Dash /> },
  { key: 'batch', name: 'Batch', head: 'Batch', sortBy: () => 0, cell: (p) => p.batch ?? <Dash /> },
  { key: 'category', name: 'Category', head: 'Category', sortBy: () => 0, cell: (p) => p.category ?? <Dash /> },
  {
    key: 'rule',
    name: 'Working rule',
    head: 'Working rule',
    width: 220,
    phone: 'hide',
    cell: (p) =>
      p.rule ? (
        <span className="two" title={ruleWords(p.rule)}>
          <span className="nowrap">{p.rule.mode === 'Fixed' ? `${p.rule.shiftName ?? 'No'} shift` : p.rule.mode === 'Auto' ? (p.rule.autoGroup ?? 'Automatic shifts') : 'Flexible hours'}</span>
          <small>{upper(restWords(p.rule.rest))}</small>
        </span>
      ) : (
        <Pill tone="miss">No rule</Pill>
      ),
  },
  { key: 'deviceNo', name: 'Device number', head: 'Device number', sortBy: () => 0, cell: (p) => <span className="num">{p.deviceNo ?? <Dash />}</span> },
  { key: 'cardNo', name: 'Card number', head: 'Card', cell: (p) => p.cardNo ?? <Dash /> },
  { key: 'phone', name: 'Phone', head: 'Phone', cell: (p) => (p.phone ? <span className="num nowrap">{p.phone}</span> : <Dash />) },
  { key: 'email', name: 'E-mail', head: 'E-mail', cell: (p) => p.email ?? <Dash /> },
  { key: 'gender', name: 'Gender', head: 'Gender', cell: (p) => p.gender ?? <Dash /> },
  { key: 'birthDate', name: 'Birth date', head: 'Birth date', sortBy: () => 0, cell: (p) => <span className="num nowrap">{showDay(p.birthDate)}</span> },
  { key: 'joinDate', name: 'Joined', head: 'Joined', sortBy: () => 0, cell: (p) => <span className="num nowrap">{showDay(p.joinDate)}</span> },
  { key: 'face', name: 'Face', head: 'Face', cell: (p) => (p.hasFace ? 'Enrolled' : <Pill tone="miss">No face</Pill>) },
  { key: 'lastPunch', name: 'Last punch', head: 'Last punch', sortBy: () => 0, cell: (p) => <span className={`num nowrap${p.lastPunch ? '' : ' faint'}`}>{whenWords(p.lastPunch)}</span> },
  {
    key: 'document',
    name: 'Next document to end',
    head: 'Document',
    width: 180,
    cell: (p) =>
      p.nextDocument && p.nextDocumentUntil ? (
        <span className="two">
          <span>{documents[p.nextDocument]}</span>
          <small>{untilWords(p.nextDocumentUntil).tone === 'ok' ? `Until ${showDay(p.nextDocumentUntil)}` : untilWords(p.nextDocumentUntil).label}</small>
        </span>
      ) : (
        <Dash />
      ),
  },
  { key: 'leftOn', name: 'Last day', head: 'Last day', sortBy: () => 0, cell: (p) => <span className="num nowrap">{showDay(p.leftOn)}</span> },
  { key: 'state', name: 'State', head: 'State', width: 150, phone: 'end', cell: (p) => <StatePill person={p} /> },
]
const usual = ['name', 'unit', 'department', 'designation', 'rule', 'lastPunch', 'state']
const Dash = () => <span className="faint">–</span>
const upper = (s: string) => s.charAt(0).toUpperCase() + s.slice(1)

export function StatePill({ person }: { person: PersonRow }) {
  const s = stateOf(person)
  return <Pill tone={s.tone}>{s.label}</Pill>
}

export default function Directory() {
  const go = useNavigate()
  const { search } = useLocation()
  const { can } = useSession()
  const choices = useListChoices()
  const { filters, change, page, size, grid } = useFilters()
  const [q, setQ] = useState(filters.q ?? '')
  const [more, setMore] = useState(false)
  const [exporting, setExporting] = useState(false)
  const [chosen, setChosen] = useState<string[]>(() => saved() ?? usual)
  const [ticked, setTicked] = useState<Set<string | number>>(new Set())
  const [action, setAction] = useState<'move' | 'group' | 'rule' | 'block' | 'leave' | 'return' | null>(null)

  // the address follows the typing after a short pause
  useEffect(() => {
    if (q.trim() === (filters.q ?? '')) return
    const t = window.setTimeout(() => change({ q: q.trim() || null }), 250)
    return () => window.clearTimeout(t)
  }, [q])
  useEffect(() => setQ((now) => (now.trim() === (filters.q ?? '') ? now : (filters.q ?? ''))), [filters.q])

  const list = useApi<{ rows: PersonRow[]; total: number }>('people', { ...filters, page, size })
  const summary = useApi<PeopleSummary>('people/summary', { unit: filters.unit, onlyUnit: filters.onlyUnit }).data
  const { rows, total } = list.data ?? {}
  const active = tags(filters, choices)
  const pages = Math.max(1, Math.ceil((total ?? 0) / size))
  useEffect(() => {
    if (total != null && page > pages) change({ page: null })
  }, [total])
  const all = useSend<void, number[]>(() => call('GET', url('people/ids', filters)), { after: (ids) => setTicked(new Set(ids)) })
  const unblock = useSend<void, { people: number }>(() => call('POST', 'people/unblock', { ids: [...ticked] }), { areas: ['people'], done: (r) => (r.people ? `${people(r.people)} unblocked` : 'None of them was blocked'), after: () => setTicked(new Set()) })

  // the profile leads back to the same list
  const open = (p: PersonRow) => void go(`/people/${p.id}`, { state: { list: search } })
  const target: Target = { ids: [...ticked] as number[] }
  const shared = { target, onClose: () => setAction(null), onDone: () => setTicked(new Set()) }
  const selectable = can('people.move', 'people.edit', 'people.block', 'people.leave')
  const shown = columns.filter((c) => c.fixed || chosen.includes(c.key))
  const none = (
    <Empty
      icon="users-three"
      title={active.length || filters.q ? 'Nobody matches' : 'Nobody here yet'}
      action={
        active.length || filters.q ? (
          <Button onClick={() => (setQ(''), change(clear))}>Clear all filters</Button>
        ) : (
          <>
            {can('people.edit') && (
              <Button kind="primary" icon="user-plus" to="/people/add">
                Add a person
              </Button>
            )}
            {can('people.import') && (
              <Button icon="file-xls" to="/people/import">
                Import from Excel
              </Button>
            )}
          </>
        )
      }
    >
      {active.length || filters.q ? 'Try a shorter word, or remove a filter.' : 'Add people one by one, or bring all of them in from an Excel file.'}
    </Empty>
  )

  return (
    <Page
      title="People"
      actions={
        <>
          <Button icon="export" onClick={() => setExporting(true)}>
            Export
          </Button>
          {can('people.edit') && (
            <Button kind="primary" icon="user-plus" to="/people/add">
              Add a person
            </Button>
          )}
        </>
      }
    >
      <Strip summary={summary} filters={filters} change={change} />
      <div className="filters people-tools">
        <Search value={q} onChange={setQ} placeholder="Name, number, card or phone" width={290} />
        {choices?.units.length !== 1 && (
          <div className="filter-wide">
            <Combobox multiple noun="units" aria-label="Unit" icon="buildings" placeholder="All units" options={unitOptions(choices?.units)} value={filters.unit} onChange={(unit) => change({ unit })} />
          </div>
        )}
        <div className="filter-wide wide-only">
          <Combobox multiple noun="departments" aria-label="Department" placeholder="All departments" options={itemOptions(choices?.departments)} value={filters.department} onChange={(department) => change({ department })} />
        </div>
        <Button icon="funnel" onClick={() => setMore(true)}>
          Filters{active.length ? ` (${active.length})` : ''}
        </Button>
        <span className="spacer" />
        <Segmented
          label="View"
          value={grid ? 'photos' : 'list'}
          onChange={(v) => change({ view: v === 'photos' ? v : null })}
          options={[
            { value: 'list', label: <span className="sr">List</span>, icon: 'list' },
            { value: 'photos', label: <span className="sr">Photos</span>, icon: 'grid-four' },
          ]}
        />
        {!grid && <ColumnPicker chosen={chosen} onChange={(c) => (setChosen(c), localStorage.setItem('fm-people-columns', JSON.stringify(c)))} />}
      </div>
      {/* always there, so that a filter never pushes the list away */}
      <div className="filter-line">
          <span className="muted num" aria-live="polite">
            {total == null ? '' : `${people(total)}${active.length || filters.q ? ' found' : ''}`}
          </span>
          {active.map((t) => (
            <span key={t.label} className="filter-tag">
              {t.label}
              <button type="button" aria-label={`Remove ${t.label}`} onClick={() => change(t.off)}>
                ×
              </button>
            </span>
          ))}
          {active.length > 0 && (
            <Button size="sm" kind="quiet" onClick={() => change(clear)}>
              Clear all
            </Button>
          )}
      </div>

      <Panel
        flush
        className="people-list"
        foot={
          !!total && (
            <>
              <span className="num">
                {count((page - 1) * size + 1)} to {count(Math.min(page * size, total))} of {people(total)}
              </span>
              <div className="row" style={{ gap: 4 }}>
                <SelectField size="sm" className="wide-only" aria-label="Rows per page" value={String(size)} onChange={(s) => change({ size: s === '50' ? null : s })} options={['25', '50', '100', '200'].map((v) => ({ value: v, label: `${v} per page` }))} />
                <IconButton size="sm" icon="caret-left" label="Previous page" disabled={page <= 1} onClick={() => change({ page: String(page - 1) })} />
                <span className="num sm nowrap">
                  {page} of {pages}
                </span>
                <IconButton size="sm" icon="caret-right" label="Next page" disabled={page >= pages} onClick={() => change({ page: String(page + 1) })} />
              </div>
            </>
          )
        }
      >
        {list.error ? (
          <Empty icon="warning-circle" title="The list could not be loaded" action={<Button onClick={() => void list.refetch()}>Try again</Button>}>
            {list.error.message}
          </Empty>
        ) : grid ? (
          rows && !rows.length ? (
            none
          ) : (
            <Photos rows={rows} selected={ticked} onSelect={selectable ? setTicked : undefined} onOpen={open} />
          )
        ) : (
          <Table
            rows={rows}
            columns={shown}
            rowKey={(p) => p.id}
            onRow={open}
            loading={list.isLoading}
            stale={list.isPlaceholderData}
            height={paneHeight('calc(100dvh - 404px)')}
            sort={{ key: filters.sort ?? 'name', desc: filters.desc === 'true' }}
            onSort={(s) => change({ sort: s.key === 'name' ? null : s.key, desc: s.desc ? 'true' : null })}
            selected={selectable ? ticked : undefined}
            onSelect={selectable ? setTicked : undefined}
            empty={none}
          />
        )}
      </Panel>

      <BulkBar selected={ticked} onClear={() => setTicked(new Set())}>
        {!!total && ticked.size < total && ticked.size >= (rows?.length ?? 0) && (
          <Button kind="quiet" size="sm" busy={all.isPending} onClick={() => all.mutate()}>
            Select all {count(Math.min(total, 5000))}
          </Button>
        )}
        {can('people.move') && (
          <Button kind="quiet" size="sm" icon="swap" onClick={() => setAction('move')}>
            Transfer
          </Button>
        )}
        {can('people.edit') && (
          <Button kind="quiet" size="sm" icon="pencil-simple" onClick={() => setAction('group')}>
            Change
          </Button>
        )}
        {can('people.edit') && (
          <Button kind="quiet" size="sm" icon="clock" onClick={() => setAction('rule')}>
            Working rule
          </Button>
        )}
        {can('people.block', 'people.leave') && (
          <Menu
            placement="bottom-end"
            trigger={
              <Button kind="quiet" size="sm" iconEnd="caret-up">
                More
              </Button>
            }
            items={[
              { label: 'Block', icon: 'prohibit', hidden: !can('people.block'), onSelect: () => setAction('block') },
              { label: 'Unblock', icon: 'lock-open', hidden: !can('people.block'), onSelect: () => unblock.mutate() },
              { label: 'Take back', icon: 'arrow-counter-clockwise', hidden: !can('people.leave'), onSelect: () => setAction('return') },
              { label: 'Mark as left', icon: 'sign-out', danger: true, hidden: !can('people.leave'), onSelect: () => setAction('leave') },
            ]}
          />
        )}
      </BulkBar>

      {action === 'move' && <MoveDialog {...shared} />}
      {action === 'group' && <GroupDialog {...shared} />}
      {action === 'rule' && <RuleDrawer {...shared} />}
      {action === 'block' && <BlockDialog {...shared} />}
      {action === 'leave' && <LeaveDialog {...shared} />}
      {action === 'return' && <ReturnDialog {...shared} />}
      <MoreFilters open={more} onClose={() => setMore(false)} filters={filters} change={change} choices={choices} total={total} />
      {exporting && <Export filters={filters} chosen={shown.map((c) => c.key)} total={total ?? 0} onClose={() => setExporting(false)} />}
    </Page>
  )
}

function saved(): string[] | null {
  try {
    const c = JSON.parse(localStorage.getItem('fm-people-columns') ?? 'null') as unknown
    return Array.isArray(c) ? c.filter((x): x is string => typeof x === 'string') : null
  } catch {
    return null
  }
}

/* ----------------------------------------------------------------- summary */

function Strip({ summary: s, filters, change }: { summary?: PeopleSummary; filters: Filters; change: Change }) {
  const month = firstOf(monthOf(today()))
  const off: FilterPatch = { noFace: null, neverPunched: null, notSeen: null, documents: null, joinedFrom: null, leftFrom: null, state: null }
  const items: { label: string; value?: number; on: boolean; patch: FilterPatch; warn?: boolean }[] = [
    { label: 'active', value: s?.active, on: false, patch: {} },
    { label: 'without a face', value: s?.noFace, on: !!filters.noFace, patch: { noFace: 'true' }, warn: true },
    { label: `not seen for ${s?.notSeenDays ?? 14} days`, value: s?.notSeen, on: !!filters.notSeen, patch: { notSeen: String(s?.notSeenDays ?? 14) }, warn: true },
    { label: 'documents ending soon', value: s?.documents, on: !!filters.documents, patch: { documents: String(s?.documentDays ?? 30) }, warn: true },
    { label: 'blocked', value: s?.blocked, on: filters.state === 'blocked', patch: { state: 'blocked' }, warn: true },
    { label: 'joined this month', value: s?.joined, on: !!filters.joinedFrom, patch: { joinedFrom: month } },
    { label: 'left this month', value: s?.left, on: !!filters.leftFrom, patch: { leftFrom: month, state: 'all' } },
  ]
  return (
    <div className="people-strip" role="group" aria-label="People at a glance. Press a figure to see who it is.">
      {items.map((i) => (
        <button key={i.label} type="button" aria-pressed={i.on} data-warn={(i.warn && !!i.value) || undefined} onClick={() => change({ ...off, ...(i.on ? {} : i.patch) })}>
          {i.value == null ? <Skeleton w={34} h={20} /> : <b className="num">{count(i.value)}</b>}
          <span>{i.label}</span>
        </button>
      ))}
    </div>
  )
}

/* ----------------------------------------------------------------- filters */

const clear: FilterPatch = { q: null, unit: [], department: [], designation: [], grade: [], batch: [], category: [], state: null, rule: null, noFace: null, neverPunched: null, notSeen: null, documents: null, joinedFrom: null, leftFrom: null, onlyUnit: null }
const states = { active: 'Active', left: 'Left', blocked: 'Blocked', all: 'Everybody' }

/** What is filtered, in words, each with the change that takes it away. */
function tags(f: Filters, c?: Choices): { label: string; off: FilterPatch }[] {
  const out: { label: string; off: FilterPatch }[] = []
  const names = (key: 'unit' | 'department' | 'designation' | 'grade' | 'batch' | 'category', list?: { id: number; name: string }[]) => {
    for (const id of f[key]) out.push({ label: list?.find((x) => x.id === id)?.name ?? '…', off: { [key]: f[key].filter((x) => x !== id) } })
  }
  names('unit', c?.units)
  if (f.onlyUnit) out.push({ label: 'Without sub-units', off: { onlyUnit: null } })
  names('department', c?.departments)
  names('designation', c?.designations)
  names('grade', c?.grades)
  names('batch', c?.batches)
  names('category', c?.categories)
  if (f.rule) out.push({ label: ruleOptions(c).find((o) => o.value === f.rule)?.label ?? 'Working rule', off: { rule: null } })
  if (f.state && f.state !== 'active') out.push({ label: states[f.state as keyof typeof states] ?? f.state, off: { state: null } })
  if (f.noFace) out.push({ label: 'No face', off: { noFace: null } })
  if (f.neverPunched) out.push({ label: 'Never punched', off: { neverPunched: null } })
  if (f.notSeen) out.push({ label: `Not seen for ${f.notSeen} days`, off: { notSeen: null } })
  if (f.documents) out.push({ label: f.documents === '0' ? 'Document ended' : `Document ends within ${f.documents} days`, off: { documents: null } })
  if (f.joinedFrom) out.push({ label: `Joined since ${showDay(f.joinedFrom)}`, off: { joinedFrom: null } })
  if (f.leftFrom) out.push({ label: `Left since ${showDay(f.leftFrom)}`, off: { leftFrom: null, state: null } })
  return out
}
const ruleOptions = (c?: Choices) => [
  ...(c?.shifts ?? []).map((s) => ({ value: `s${s.id}`, label: `${s.name} (${s.code})`, hint: 'Fixed shift' })),
  ...(c?.autoGroups ?? []).map((g) => ({ value: `g${g.id}`, label: g.name, hint: 'Automatic' })),
  { value: 'flexible', label: 'Flexible hours' },
  { value: 'none', label: 'No working rule' },
]

function MoreFilters({ open, onClose, filters: f, change, choices: c, total }: { open: boolean; onClose: () => void; filters: Filters; change: Change; choices?: Choices; total?: number }) {
  const lists = [
    ['department', 'Department', c?.departments, 'departments'],
    ['designation', 'Designation', c?.designations, 'designations'],
    ['grade', 'Grade', c?.grades, 'grades'],
    ['batch', 'Batch', c?.batches, 'batches'],
    ['category', 'Category', c?.categories, 'categories'],
  ] as const
  return (
    <Drawer
      open={open}
      onClose={onClose}
      title="Filters"
      width={440}
      footer={
        <>
          <Button kind="quiet" onClick={() => change(clear)}>
            Clear all
          </Button>
          <Button kind="primary" onClick={onClose}>
            {total == null ? 'Show' : `Show ${people(total)}`}
          </Button>
        </>
      }
    >
      <div className="stack">
        <div className="row">
          <Segmented label="State" value={(f.state ?? 'active') as keyof typeof states} onChange={(s) => change({ state: s === 'active' ? null : s, leftFrom: null })} options={(Object.keys(states) as (keyof typeof states)[]).map((value) => ({ value, label: states[value] }))} />
        </div>
        <Combobox multiple noun="units" label="Unit" placeholder="All units" options={unitOptions(c?.units)} value={f.unit} onChange={(unit) => change({ unit })} />
        {f.unit.length > 0 && <Switch label="Include units below" checked={!f.onlyUnit} onChange={(on) => change({ onlyUnit: on ? null : 'true' })} />}
        {lists.map(([key, label, list, noun]) => (
          <Combobox key={key} multiple noun={noun} label={label} placeholder={`All ${noun}`} options={itemOptions(list)} value={f[key]} onChange={(v) => change({ [key]: v })} />
        ))}
        <Combobox label="Working rule" placeholder="Any" clearable options={ruleOptions(c)} value={f.rule ?? null} onChange={(rule) => change({ rule })} />
        <SelectField label="Not seen" value={f.neverPunched ? 'never' : (f.notSeen ?? '')} onChange={(v) => change({ neverPunched: v === 'never' ? 'true' : null, notSeen: v === 'never' ? null : v || null })} options={[{ value: '', label: 'Does not matter' }, ...withValue(['3', '7', '14', '30', '60', '90'], f.notSeen).map((n) => ({ value: n, label: `No punch for ${n} days` })), { value: 'never', label: 'Never punched' }]} />
        <SelectField label="Documents" value={f.documents ?? ''} onChange={(v) => change({ documents: v || null })} options={[{ value: '', label: 'Does not matter' }, { value: '0', label: 'One has ended' }, ...withValue(['14', '30', '60', '90'], f.documents === '0' ? undefined : f.documents).map((n) => ({ value: n, label: `One ends within ${n} days` }))]} />
        <Switch label="Without a face" hint="Nobody has enrolled them yet" checked={!!f.noFace} onChange={(on) => change({ noFace: on ? 'true' : null })} />
      </div>
    </Drawer>
  )
}
const withValue = (list: string[], v?: string) => (v && !list.includes(v) ? [...list, v].sort((a, b) => Number(a) - Number(b)) : list)

function ColumnPicker({ chosen, onChange }: { chosen: string[]; onChange: (c: string[]) => void }) {
  return (
    <Popover placement="bottom-end" trigger={<IconButton icon="columns" label="Choose columns" />}>
      <div className="column-picker">
        <div className="menu-title">Columns</div>
        {columns
          .filter((c) => !c.fixed)
          .map((c) => (
            <Checkbox key={c.key} checked={chosen.includes(c.key)} onChange={(on) => onChange(on ? [...chosen, c.key] : chosen.filter((k) => k !== c.key))}>
              {c.name}
            </Checkbox>
          ))}
        <Button size="sm" kind="quiet" onClick={() => onChange(usual)}>
          Back to the usual ones
        </Button>
      </div>
    </Popover>
  )
}

/* ------------------------------------------------------------------ export */

function Export({ filters, chosen, total, onClose }: { filters: Filters; chosen: string[]; total: number; onClose: () => void }) {
  const { can } = useSession()
  const [every, setEvery] = useState(false)
  const [privately, setPrivately] = useState(false)
  const address = (format: string) => url('people/export', { ...filters, columns: every ? null : ['empNo', ...chosen, ...(chosen.includes('rule') ? ['rest'] : [])].join(','), privately, format })
  return (
    <Dialog
      open
      title={`Export ${people(total)}`}
      sub="Everybody who matches the filters, on all pages."
      width={460}
      onClose={onClose}
      footer={
        <>
          <Button href={address('csv')} icon="file-csv">
            CSV
          </Button>
          <Button kind="primary" href={address('xlsx')} icon="file-xls">
            Excel
          </Button>
        </>
      }
    >
      <div className="stack">
        <Segmented label="Columns" value={every ? 'all' : 'shown'} onChange={(v) => setEvery(v === 'all')} options={[{ value: 'shown', label: 'Columns of the list' }, { value: 'all', label: 'All columns' }]} />
        {can('people.private') && <Switch label="Add private details" hint="Address, PF, ESI, PAN and family contacts. The export is written to the audit trail" checked={privately} onChange={setPrivately} />}
        {can('people.import') && (
          <p className="muted sm">
            To change many people in Excel and send them back, take the{' '}
            <a className="link" href={url('people/import/template', { ...filters, filled: true })}>
              file for updating
            </a>{' '}
            instead.
          </p>
        )}
      </div>
    </Dialog>
  )
}

/* ------------------------------------------------------------------ photos */

function Photos({ rows, selected, onSelect, onOpen }: { rows?: PersonRow[]; selected: Set<string | number>; onSelect?: (s: Set<string | number>) => void; onOpen: (p: PersonRow) => void }) {
  const blank = useMemo(() => Array.from({ length: 12 }, (_, i) => i), [])
  return (
    <ul className="photos">
      {!rows && blank.map((i) => <Skeleton key={i} h={214} r={14} />)}
      {rows?.map((p) => {
        const s = stateOf(p)
        const years = age(p.joinDate)
        return (
          <li key={p.id} data-selected={selected.has(p.id) || undefined}>
            {onSelect && (
              <Checkbox
                aria-label={`Select ${p.name}`}
                checked={selected.has(p.id)}
                onChange={(on) => {
                  const next = new Set(selected)
                  if (on) next.add(p.id)
                  else next.delete(p.id)
                  onSelect(next)
                }}
              />
            )}
            <button type="button" onClick={() => onOpen(p)}>
              <Avatar name={p.name} src={file(p.photoId)} size={92} />
              <b className="truncate">{p.name}</b>
              <span className="truncate">
                {p.empNo}
                {p.designation && `, ${p.designation}`}
              </span>
              <span className="truncate faint">{p.unit}</span>
              {s.label === 'Active' ? <span className="faint">{years ? `${years} ${years === 1 ? 'year' : 'years'} here` : 'New'}</span> : <Pill tone={s.tone}>{s.label}</Pill>}
            </button>
          </li>
        )
      })}
    </ul>
  )
}
