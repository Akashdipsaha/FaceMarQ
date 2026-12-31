import { useMemo, useState } from 'react'
import type { ContactInput, ContactRow, MoveEffect, UnitImport, UnitInput, UnitRow, UnitTypeInput, UnitTypeRow } from '@/api/setup'
import { call, fieldError, refresh, url, useApi, useChoices, useSend } from '@/app/api'
import { useSession } from '@/app/session'
import { today } from '@/lib/dates'
import { Button, Combobox, DateField, Dialog, Drawer, Empty, FileDrop, IconButton, Menu, Note, NumberField, Page, Panel, Pill, SelectField, Table, Tabs, TextArea, TextField, confirm, count, toast } from '@/ui'
import { Hint, SearchBox, many, people, tree, useAddress } from './parts.tsx'

type Tab = 'units' | 'types' | 'contacts'

export default function Units() {
  const a = useAddress()
  const tab = (['units', 'types', 'contacts'] as const).find((t) => t === a.get('tab')) ?? 'units'
  const [open, setOpen] = useState<{ row: UnitRow | null; parentId?: number } | null>(null)
  const [type, setType] = useState<UnitTypeRow | 'new' | null>(null)
  const [contact, setContact] = useState<ContactRow | 'new' | null>(null)
  const [load, setLoad] = useState(false)
  const units = useApi<UnitRow[]>('setup/units')
  const types = useApi<UnitTypeRow[]>('setup/unit-types')
  const contacts = useApi<ContactRow[]>('setup/contacts')
  const failed = units.error ?? types.error ?? contacts.error
  return (
    <Page
      title="Units"
      lead="Companies, mills and departments. People and terminals belong to a unit, and users see the units you give them."
      actions={
        <>
          {tab === 'units' && (
            <Button icon="file-arrow-up" onClick={() => setLoad(true)}>
              From Excel
            </Button>
          )}
          <Button kind="primary" icon="plus" disabled={!types.data} onClick={() => (tab === 'units' ? setOpen({ row: null }) : tab === 'types' ? setType('new') : setContact('new'))}>
            {tab === 'units' ? 'Add unit' : tab === 'types' ? 'Add type' : 'Add contact'}
          </Button>
        </>
      }
    >
      <Tabs<Tab>
        label="Units"
        value={tab}
        onChange={(t) => a.set({ tab: t === 'units' ? null : t, q: null })}
        tabs={[
          { value: 'units', label: 'Units' },
          { value: 'types', label: 'Types' },
          { value: 'contacts', label: 'Contacts' },
        ]}
      />
      {failed && !units.data ? (
        <Note tone="absent">{failed.message}</Note>
      ) : tab === 'units' ? (
        <Tree rows={units.data} onOpen={(row) => setOpen({ row })} onBelow={(parentId) => setOpen({ row: null, parentId })} />
      ) : tab === 'types' ? (
        <Types rows={types.data} onOpen={setType} />
      ) : (
        <Contacts rows={contacts.data} onOpen={setContact} />
      )}
      {open && types.data && <Edit key={open.row?.id ?? 'new'} row={open.row} parentId={open.parentId} units={units.data ?? []} types={types.data} contacts={contacts.data ?? []} onClose={() => setOpen(null)} />}
      {type && <TypeForm key={type === 'new' ? 'new' : type.id} row={type === 'new' ? null : type} types={types.data ?? []} onClose={() => setType(null)} />}
      {contact && <ContactForm key={contact === 'new' ? 'new' : contact.id} row={contact === 'new' ? null : contact} onClose={() => setContact(null)} />}
      {load && <Import onClose={() => setLoad(false)} />}
    </Page>
  )
}

/* ------------------------------------------------------------------------------ the tree */

function Tree({ rows, onOpen, onBelow }: { rows: UnitRow[] | undefined; onOpen: (r: UnitRow) => void; onBelow: (id: number) => void }) {
  const a = useAddress()
  const me = useSession()
  const [move, setMove] = useState<UnitRow | null>(null)
  const [shut, setShut] = useState<Set<number>>(new Set())
  const old = a.get('archived') === 'true'
  const q = (a.get('q') ?? '').toLowerCase()
  const archived = rows?.filter((r) => r.archived).length ?? 0
  const list = useMemo(() => {
    if (!rows) return undefined
    const all = tree(rows.filter((r) => old || !r.archived))
    // everybody below counts for a unit as well
    const sum = new Map<number, { people: number; terminals: number; below: number }>()
    for (const { item } of [...all].reverse()) {
      const own = sum.get(item.id) ?? { people: 0, terminals: 0, below: 0 }
      own.people += item.people
      own.terminals += item.terminals
      sum.set(item.id, own)
      if (item.parentId != null) {
        const up = sum.get(item.parentId) ?? { people: 0, terminals: 0, below: 0 }
        sum.set(item.parentId, { people: up.people + own.people, terminals: up.terminals + own.terminals, below: up.below + own.below + 1 })
      }
    }
    const out: { row: UnitRow; depth: number; people: number; terminals: number; below: number }[] = []
    let hideBelow = Infinity
    for (const { item, depth } of all) {
      if (q) {
        if (`${item.name} ${item.code} ${item.contact ?? ''}`.toLowerCase().includes(q)) out.push({ row: item, depth: 0, ...sum.get(item.id)! })
        continue
      }
      if (depth > hideBelow) continue
      hideBelow = shut.has(item.id) ? depth : Infinity
      out.push({ row: item, depth, ...sum.get(item.id)! })
    }
    return out
  }, [rows, old, q, shut])
  const archive = useSend(({ row, on }: { row: UnitRow; on: boolean }) => call('POST', `setup/units/${row.id}/archive`, { archived: on }), { areas: ['setup', 'choices'], done: (_, { row, on }) => (on ? `${row.name} archived` : `${row.name} is in use again`) })
  return (
    <>
      <div className="filters">
        <SearchBox placeholder="Name, code or contact" />
        {(archived > 0 || old) && (
          <Button size="sm" kind={old ? 'tint' : 'quiet'} onClick={() => a.set({ archived: old ? null : 'true' })}>
            {old ? 'Hide archived' : `Show ${count(archived)} archived`}
          </Button>
        )}
      </div>
      <Panel flush>
        <Table
          rows={list}
          loading={!rows}
          rowKey={(r) => r.row.id}
          onRow={(r) => onOpen(r.row)}
          caption="Units"
          columns={[
            {
              key: 'name',
              head: 'Unit',
              phone: 'title',
              cell: ({ row, depth, below }) => (
                <span className="st-node" style={{ '--depth': depth } as React.CSSProperties}>
                  {below > 0 && !q ? (
                    <span data-stop>
                      <IconButton
                        size="sm"
                        icon={shut.has(row.id) ? 'caret-right' : 'caret-down'}
                        label={shut.has(row.id) ? `Show the units below ${row.name}` : `Hide the units below ${row.name}`}
                        onClick={(e) => {
                          e.stopPropagation()
                          setShut((s) => (s.has(row.id) ? new Set([...s].filter((x) => x !== row.id)) : new Set(s).add(row.id)))
                        }}
                      />
                    </span>
                  ) : (
                    <span className="st-leaf" />
                  )}
                  <span className="st-two">
                    <b>{row.name}</b>
                    <span>
                      {row.code}, {row.type}
                      {!row.hasOwnParent && ', below a unit you do not see'}
                    </span>
                  </span>
                  {row.archived && <Pill>Archived</Pill>}
                </span>
              ),
            },
            {
              key: 'people',
              head: 'People',
              align: 'right',
              width: 110,
              cell: (r) => (
                <span className="num" title={r.below ? `${count(r.row.people)} directly in this unit` : undefined}>
                  {count(r.people)}
                </span>
              ),
            },
            { key: 'terminals', head: 'Terminals', align: 'right', width: 110, cell: (r) => <span className="num">{count(r.terminals)}</span> },
            { key: 'contact', head: 'Contact', width: 190, phone: 'hide', cell: ({ row }) => (row.contact ? <span className="st-two"><span className="ink">{row.contact}</span>{row.contactPhone && <span className="num">{row.contactPhone}</span>}</span> : <span className="faint">–</span>) },
            { key: 'holidays', head: 'Holidays', width: 180, phone: 'hide', cell: ({ row }) => row.holidayGroup ?? <span className="faint">None</span> },
            { key: 'place', head: 'Phone punches', width: 150, phone: 'hide', cell: ({ row }) => (row.latitude != null ? <span className="nowrap">Within {count(row.radiusMetres)} m</span> : <span className="faint">No place set</span>) },
            {
              key: 'menu',
              head: '',
              label: 'More',
              width: 60,
              phone: 'end',
              cell: ({ row }) => (
                <span data-stop onClick={(e) => e.stopPropagation()}>
                  <Menu
                    trigger={<IconButton icon="dots-three" label={`More for ${row.name}`} size="sm" />}
                    items={[
                      { label: 'Change', icon: 'pencil-simple', onSelect: () => onOpen(row) },
                      { label: 'Add a unit below', icon: 'plus', onSelect: () => onBelow(row.id), hidden: row.archived },
                      { label: 'Move', icon: 'arrows-left-right', onSelect: () => setMove(row) },
                      { separator: true },
                      row.archived
                        ? { label: 'Use again', icon: 'arrow-counter-clockwise', onSelect: () => archive.mutate({ row, on: false }) }
                        : {
                            label: 'Archive',
                            icon: 'archive',
                            onSelect: async () => (await confirm({ title: `Archive ${row.name}?`, body: 'It can no longer be chosen. Its past attendance stays in the reports.', action: 'Archive' })) && archive.mutate({ row, on: true }),
                          },
                    ]}
                  />
                </span>
              ),
            },
          ]}
          empty={
            <Empty icon="tree-structure" title={q ? 'Nothing matches' : 'No units yet'}>
              {q ? 'Try a shorter word.' : 'Add your company first, then its mills or branches below it.'}
            </Empty>
          }
        />
      </Panel>
      {move && rows && <Move row={move} rows={rows} all={me.isAdmin} onClose={() => setMove(null)} />}
    </>
  )
}

function Move({ row, rows, all, onClose }: { row: UnitRow; rows: UnitRow[]; all: boolean; onClose: () => void }) {
  const [parentId, setParent] = useState(row.parentId)
  const below = useMemo(() => {
    const ids = new Set([row.id])
    for (const { item } of tree(rows)) if (item.parentId != null && ids.has(item.parentId)) ids.add(item.id)
    return ids
  }, [row, rows])
  const options = tree(rows.filter((r) => !r.archived && !below.has(r.id))).map(({ item, depth }) => ({ value: item.id, label: item.name, hint: item.type, depth }))
  const changed = parentId !== row.parentId
  const [check, setCheck] = useState<{ to: number | null; data?: MoveEffect; error?: string }>()
  const choose = (to: number | null) => {
    setParent(to)
    if (to === row.parentId) return setCheck(undefined)
    call<MoveEffect>('POST', `setup/units/${row.id}/move/check`, { parentId: to }).then(
      (data) => setCheck({ to, data }),
      (e: Error) => setCheck({ to, error: e.message }),
    )
  }
  const save = useSend(() => call('POST', `setup/units/${row.id}/move`, { parentId }), { areas: ['setup', 'choices'], done: `${row.name} moved`, after: onClose })
  const now = check?.to === parentId ? check : undefined
  return (
    <Dialog
      open
      title={`Move ${row.name}`}
      onClose={onClose}
      onSubmit={() => changed && !now?.error && save.mutate()}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button kind="primary" submit busy={save.isPending} disabled={!changed || !!now?.error}>
            Move
          </Button>
        </>
      }
    >
      <div className="stack">
        <p className="muted">Everything below it moves along. People, terminals and past days stay as they are.</p>
        <Combobox label="New place, below" options={options} value={parentId} clearable={all} placeholder={all ? 'At the top' : 'Choose a unit'} onChange={choose} error={now?.error ?? fieldError(save.error, 'parentId')} />
        <div className="st-effect" aria-live="polite">
          {changed && now?.data && (now.data.gains.length + now.data.loses.length === 0 ? <Hint>The same users see it as before.</Hint> : null)}
          {!!now?.data?.gains.length && <Note tone="late">Will see it too: {now.data.gains.join(', ')}</Note>}
          {!!now?.data?.loses.length && <Note tone="late">Will not see it any more: {now.data.loses.join(', ')}</Note>}
        </div>
      </div>
    </Dialog>
  )
}

/* -------------------------------------------------------------------------------- one unit */

/** Reads "22.5726, 88.3639", also with degree signs, N and E, or copied out of a map address. */
export function readPlace(text: string): { latitude: number; longitude: number } | null {
  const hit = /(-?\d{1,2}(?:\.\d+)?)\s*°?\s*([NS])?\s*[,; ]\s*(-?\d{1,3}(?:\.\d+)?)\s*°?\s*([EW])?/i.exec(/[@=](-?\d+\.\d+,-?\d+\.\d+)/.exec(text)?.[1] ?? text.trim())
  if (!hit) return null
  const latitude = Number(hit[1]) * (/s/i.test(hit[2] ?? '') ? -1 : 1)
  const longitude = Number(hit[3]) * (/w/i.test(hit[4] ?? '') ? -1 : 1)
  return Math.abs(latitude) <= 90 && Math.abs(longitude) <= 180 ? { latitude, longitude } : null
}
const metres = (a: { latitude: number; longitude: number }, b: { latitude: number; longitude: number }) => {
  const r = Math.PI / 180
  const h = Math.sin(((b.latitude - a.latitude) * r) / 2) ** 2 + Math.cos(a.latitude * r) * Math.cos(b.latitude * r) * Math.sin(((b.longitude - a.longitude) * r) / 2) ** 2
  return 12_742_000 * Math.asin(Math.sqrt(h))
}

function Edit({ row, parentId, units, types, contacts, onClose }: { row: UnitRow | null; parentId?: number; units: UnitRow[]; types: UnitTypeRow[]; contacts: ContactRow[]; onClose: () => void }) {
  const lists = useChoices()
  const me = useSession()
  const above = units.find((u) => u.id === parentId)
  const fits = (parent: UnitRow | undefined) => types.find((t) => t.parentId === (parent?.typeId ?? null))?.id ?? types.at(-1)?.id ?? 0
  const start: UnitInput = {
    code: row?.code ?? '',
    name: row?.name ?? '',
    typeId: row?.typeId ?? fits(above),
    parentId: row?.parentId ?? parentId ?? null,
    contactId: row?.contactId ?? null,
    address: row?.address ?? '',
    latitude: row?.latitude ?? null,
    longitude: row?.longitude ?? null,
    radiusMetres: row?.radiusMetres ?? 200,
    holidayGroupId: row ? row.holidayGroupId : (above?.holidayGroupId ?? null),
    recalculateFrom: `${today().slice(0, 7)}-01`,
  }
  const [form, setForm] = useState(start)
  const [typed, setTyped] = useState(false)
  const [place, setPlace] = useState(start.latitude != null ? `${start.latitude}, ${start.longitude}` : '')
  const [placeError, setPlaceError] = useState<string>()
  const [device, setDevice] = useState<{ latitude: number; longitude: number; accuracy: number } | 'asking' | null>(null)
  const set = (x: Partial<UnitInput>) => setForm((f) => ({ ...f, ...x }))
  const save = useSend(() => call(row ? 'PUT' : 'POST', `setup/units${row ? `/${row.id}` : ''}`, form), { areas: ['setup', 'choices'], done: `${form.name} saved`, after: onClose })
  const wrong = (f: string) => fieldError(save.error, f)
  const type = types.find((t) => t.id === form.typeId)
  const parent = units.find((u) => u.id === form.parentId)
  const odd = type?.parentId != null && parent && parent.typeId !== type.parentId
  const locate = () => {
    setPlaceError(undefined)
    if (!navigator.geolocation || !window.isSecureContext) return setPlaceError('This browser gives its location only over https. Paste the coordinates instead.')
    setDevice('asking')
    navigator.geolocation.getCurrentPosition(
      ({ coords }) => {
        const p = { latitude: +coords.latitude.toFixed(6), longitude: +coords.longitude.toFixed(6), accuracy: Math.round(coords.accuracy) }
        setDevice(p)
        if (form.latitude == null) {
          setPlace(`${p.latitude}, ${p.longitude}`)
          set({ latitude: p.latitude, longitude: p.longitude })
        }
      },
      () => {
        setDevice(null)
        setPlaceError('The location was not given. Allow it in the browser, or paste the coordinates.')
      },
      { enableHighAccuracy: true, timeout: 15_000 },
    )
  }
  const away = device && device !== 'asking' && form.latitude != null ? metres(device, { latitude: form.latitude, longitude: form.longitude! }) : null
  /** A new unit takes the usual type and the holidays of the place it is put, until somebody chooses otherwise. */
  const below = (id: number | null) => {
    const [before, next] = [units.find((u) => u.id === form.parentId), units.find((u) => u.id === id)]
    set({ parentId: id, ...(typed ? {} : { typeId: fits(next) }), ...(form.holidayGroupId === (before?.holidayGroupId ?? null) ? { holidayGroupId: next?.holidayGroupId ?? null } : {}) })
  }
  const calendar = !!row && form.holidayGroupId !== row.holidayGroupId
  return (
    <Drawer
      open
      width={600}
      title={row ? row.name : 'Add unit'}
      sub={row ? `${people(row.people)} and ${many(row.terminals, 'terminal')} directly here${row.shared ? `, punches also at ${many(row.shared, 'other terminal')}` : ''}` : undefined}
      onClose={onClose}
      dirty={JSON.stringify(form) !== JSON.stringify(start) && !save.isSuccess}
      onSubmit={() => {
        if (place.trim() && form.latitude == null) return setPlaceError('These are not coordinates. They look like 22.5726, 88.3639.')
        save.mutate()
      }}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button kind="primary" submit busy={save.isPending}>
            Save
          </Button>
        </>
      }
    >
      <div className="stack st-form">
        <div className="fields">
          <div className="full">
            <TextField label="Name" value={form.name ?? ''} onChange={(name) => set({ name })} error={wrong('name')} autoFocus maxLength={200} />
          </div>
          <TextField label="Code" hint="Short, for reports and imports" value={form.code ?? ''} onChange={(code) => set({ code })} error={wrong('code')} maxLength={50} />
          <SelectField label="Type" value={form.typeId} onChange={(typeId) => (setTyped(true), set({ typeId }))} options={types.map((t) => ({ value: t.id, label: t.name }))} error={wrong('typeId')} />
          {!row && (
            <div className="full">
              <Combobox label="Belongs below" clearable={me.isAdmin} placeholder={me.isAdmin ? 'Nothing, it is at the top' : 'Choose a unit'} options={tree(units.filter((u) => !u.archived)).map(({ item, depth }) => ({ value: item.id, label: item.name, hint: item.type, depth }))} value={form.parentId} onChange={below} error={wrong('parentId')} />
            </div>
          )}
        </div>
        {odd && <Hint>A {type!.name.toLowerCase()} usually stands below a {types.find((t) => t.id === type!.parentId)?.name.toLowerCase()}. You can save it this way as well.</Hint>}
        <h3>Contact and address</h3>
        <Combobox label="Contact" hint="Gets a call when a terminal here is silent" clearable options={contacts.map((c) => ({ value: c.id, label: c.name, hint: c.phone ?? c.email ?? '' }))} value={form.contactId} onChange={(contactId) => set({ contactId })} placeholder="Nobody" emptyText="Add people under Contacts first" error={wrong('contactId')} />
        <TextArea label="Address" optional rows={2} value={form.address ?? ''} onChange={(address) => set({ address })} error={wrong('address')} />
        <h3>Holidays</h3>
        <Combobox label="Holiday calendar" hint="Counts for everybody here without a calendar of their own" clearable options={(lists?.holidayGroups ?? []).map((g) => ({ value: g.id, label: g.name }))} value={form.holidayGroupId} onChange={(holidayGroupId) => set({ holidayGroupId })} placeholder="No holidays" error={wrong('holidayGroupId')} />
        {calendar && <DateField label="Count the other holidays from" hint="Attendance is worked out again from this day. Closed months stay as they are." value={form.recalculateFrom} max={today()} onChange={(recalculateFrom) => set({ recalculateFrom })} error={wrong('recalculateFrom')} />}
        <h3>Place for phone punches</h3>
        <div className="st-place">
          <TextField
            label="Coordinates"
            optional
            placeholder="22.5726, 88.3639"
            icon="map-pin"
            value={place}
            hint={form.latitude != null ? `North ${form.latitude}, east ${form.longitude}` : 'Paste them from any map: press long on the gate, then copy the two numbers'}
            error={placeError ?? wrong('place')}
            onChange={(t) => {
              const p = readPlace(t)
              setPlace(t)
              setPlaceError(undefined)
              set(p ?? { latitude: null, longitude: null })
            }}
          />
          <Button icon="target" busy={device === 'asking'} onClick={locate}>
            I am here now
          </Button>
        </div>
        {device && device !== 'asking' && (
          <Note
            tone={away != null && away > (form.radiusMetres ?? 0) ? 'late' : 'ok'}
            action={
              away != null && away > 1 ? (
                <Button
                  size="sm"
                  onClick={() => {
                    setPlace(`${device.latitude}, ${device.longitude}`)
                    set({ latitude: device.latitude, longitude: device.longitude })
                  }}
                >
                  Use mine
                </Button>
              ) : undefined
            }
          >
            {away == null ? 'Your location is known.' : away <= 1 ? 'The place is where you stand.' : `You are ${away < 1000 ? `${Math.round(away)} m` : `${(away / 1000).toFixed(1)} km`} away from it.`} Accurate to {count(device.accuracy)} m.
          </Note>
        )}
        <div className="st-short">
          <NumberField label="Radius" suffix="metres" value={form.radiusMetres} onChange={(radiusMetres) => set({ radiusMetres })} disabled={form.latitude == null} error={wrong('radiusMetres')} hint="Phones are often 50 m off, so 150 m or more works best" />
        </div>
      </div>
    </Drawer>
  )
}

/* -------------------------------------------------------------------- types and contacts */

function Types({ rows, onOpen }: { rows: UnitTypeRow[] | undefined; onOpen: (r: UnitTypeRow) => void }) {
  const list = useMemo(() => rows && tree(rows), [rows])
  return (
    <Panel flush title="Types" sub="The levels of your company, such as company, mill and department">
      <Table
        rows={list}
        loading={!rows}
        rowKey={(r) => r.item.id}
        onRow={(r) => onOpen(r.item)}
        columns={[
          {
            key: 'name',
            head: 'Type',
            phone: 'title',
            cell: ({ item, depth }) => (
              <span className="st-node" style={{ '--depth': depth } as React.CSSProperties}>
                <b>{item.name}</b>
              </span>
            ),
          },
          { key: 'units', head: 'Units', align: 'right', width: 140, phone: 'end', cell: ({ item }) => <span className="num">{count(item.units)}</span> },
        ]}
        empty={<Empty icon="stack" title="No types yet">Add the first level, for example "Company".</Empty>}
      />
    </Panel>
  )
}

function TypeForm({ row, types, onClose }: { row: UnitTypeRow | null; types: UnitTypeRow[]; onClose: () => void }) {
  const [form, setForm] = useState<UnitTypeInput>({ name: row?.name ?? '', parentId: row?.parentId ?? null })
  const save = useSend(() => call(row ? 'PUT' : 'POST', `setup/unit-types${row ? `/${row.id}` : ''}`, form), { areas: ['setup', 'choices'], done: `${form.name} saved`, after: onClose })
  const remove = useSend(() => call('DELETE', `setup/unit-types/${row!.id}`), { areas: ['setup'], done: `${row?.name} deleted`, after: onClose })
  return (
    <Dialog
      open
      title={row ? 'Change type' : 'Add type'}
      onClose={onClose}
      onSubmit={() => save.mutate()}
      footer={
        <>
          {row && row.units === 0 && (
            <Button kind="danger-quiet" className="st-left" busy={remove.isPending} onClick={async () => (await confirm({ title: `Delete ${row.name}?`, action: 'Delete', danger: true })) && remove.mutate()}>
              Delete
            </Button>
          )}
          <Button onClick={onClose}>Cancel</Button>
          <Button kind="primary" submit busy={save.isPending}>
            Save
          </Button>
        </>
      }
    >
      <div className="stack">
        <TextField label="Name" value={form.name ?? ''} onChange={(name) => setForm({ ...form, name })} error={fieldError(save.error, 'name')} autoFocus maxLength={60} />
        <Combobox label="Usually below" clearable placeholder="Nothing, it is the top level" options={types.filter((t) => t.id !== row?.id).map((t) => ({ value: t.id, label: t.name }))} value={form.parentId} onChange={(parentId) => setForm({ ...form, parentId })} error={fieldError(save.error, 'parentId')} />
      </div>
    </Dialog>
  )
}

function Contacts({ rows, onOpen }: { rows: ContactRow[] | undefined; onOpen: (r: ContactRow) => void }) {
  return (
    <Panel flush title="Contacts" sub="Whom to call when something is wrong at a unit or terminal">
      <Table
        rows={rows}
        loading={!rows}
        rowKey={(r) => r.id}
        onRow={onOpen}
        columns={[
          { key: 'name', head: 'Name', phone: 'title', cell: (r) => <b>{r.name}</b>, sortBy: (r) => r.name },
          { key: 'phone', head: 'Phone', width: 180, cell: (r) => <span className="num nowrap">{r.phone ?? '–'}</span> },
          { key: 'email', head: 'E-mail', width: 280, cell: (r) => <span className="truncate">{[r.email, r.secondEmail].filter(Boolean).join(', ') || '–'}</span> },
          { key: 'used', head: 'Used for', width: 210, cell: (r) => (r.units + r.terminals ? `${many(r.units, 'unit')}, ${many(r.terminals, 'terminal')}` : <span className="faint">Nothing yet</span>) },
        ]}
        empty={<Empty icon="address-book" title="No contacts yet">Add the people who look after your units and terminals.</Empty>}
      />
    </Panel>
  )
}

function ContactForm({ row, onClose }: { row: ContactRow | null; onClose: () => void }) {
  const [form, setForm] = useState<ContactInput>({ name: row?.name ?? '', phone: row?.phone ?? '', email: row?.email ?? '', secondEmail: row?.secondEmail ?? '' })
  const save = useSend(() => call(row ? 'PUT' : 'POST', `setup/contacts${row ? `/${row.id}` : ''}`, form), { areas: ['setup'], done: `${form.name} saved`, after: onClose })
  const remove = useSend(() => call('DELETE', `setup/contacts/${row!.id}`), { areas: ['setup'], done: `${row?.name} deleted`, after: onClose })
  const wrong = (f: string) => fieldError(save.error, f)
  return (
    <Dialog
      open
      title={row ? 'Change contact' : 'Add contact'}
      onClose={onClose}
      onSubmit={() => save.mutate()}
      footer={
        <>
          {row && !row.units && !row.terminals && (
            <Button kind="danger-quiet" className="st-left" busy={remove.isPending} onClick={async () => (await confirm({ title: `Delete ${row.name}?`, action: 'Delete', danger: true })) && remove.mutate()}>
              Delete
            </Button>
          )}
          <Button onClick={onClose}>Cancel</Button>
          <Button kind="primary" submit busy={save.isPending}>
            Save
          </Button>
        </>
      }
    >
      <div className="stack">
        <TextField label="Name" value={form.name ?? ''} onChange={(name) => setForm({ ...form, name })} error={wrong('name')} autoFocus maxLength={120} />
        <TextField label="Phone" type="tel" value={form.phone ?? ''} onChange={(phone) => setForm({ ...form, phone })} error={wrong('phone')} />
        <TextField label="E-mail" value={form.email ?? ''} onChange={(email) => setForm({ ...form, email })} error={wrong('email')} />
        <TextField label="Second e-mail" optional value={form.secondEmail ?? ''} onChange={(secondEmail) => setForm({ ...form, secondEmail })} error={wrong('secondEmail')} />
      </div>
    </Dialog>
  )
}

/* ------------------------------------------------------------------------------ from Excel */

function Import({ onClose }: { onClose: () => void }) {
  const [file, setFile] = useState<File | null>(null)
  const send = (f: File, save: boolean) => {
    const body = new FormData()
    body.append('file', f)
    return call<UnitImport>('POST', url('setup/units/import', { save }), body)
  }
  const check = useSend((f: File) => send(f, false))
  const save = useSend(() => send(file!, true), {
    after: (r) => {
      void refresh('setup', 'choices')
      toast.ok(`${many(r.saved, 'unit')} saved`)
      onClose()
    },
  })
  const lines = check.data?.lines
  const bad = lines?.filter((l) => l.problem).length ?? 0
  return (
    <Drawer
      open
      width={820}
      title="Units from Excel"
      sub={lines ? `${many(lines.length, 'line')}, ${bad ? `${count(bad)} with a problem` : 'all of them good'}` : 'Nothing is saved before you have seen the result'}
      onClose={onClose}
      footer={
        <>
          <Button icon="download-simple" href={url('setup/units/template')} className="st-left">
            Template
          </Button>
          <Button onClick={onClose}>Cancel</Button>
          <Button kind="primary" disabled={!lines || bad > 0} busy={save.isPending} onClick={() => save.mutate()}>
            {lines ? `Save ${many(lines.length, 'unit')}` : 'Save'}
          </Button>
        </>
      }
    >
      <div className="stack">
        <FileDrop accept=".xlsx" busy={check.isPending} title={file ? file.name : 'Drop the Excel file here'} hint="Columns: Code, Name, Type, Parent code, Contact. A known code changes that unit." onFile={(f) => (setFile(f), check.mutate(f))} />
        {lines && (
          <Panel flush>
            <Table
              rows={[...lines].sort((a, b) => Number(!!b.problem) - Number(!!a.problem))}
              rowKey={(l) => l.line}
              dense
              columns={[
                { key: 'line', head: 'Line', width: 62, cell: (l) => <span className="num">{l.line}</span> },
                { key: 'code', head: 'Code', width: 110, cell: (l) => l.code },
                { key: 'name', head: 'Name', phone: 'title', cell: (l) => <b>{l.name}</b> },
                { key: 'type', head: 'Type', width: 110, cell: (l) => l.type ?? '–' },
                { key: 'parent', head: 'Below', width: 90, cell: (l) => l.parent ?? '–' },
                { key: 'state', head: 'Result', width: 230, phone: 'end', cell: (l) => (l.problem ? <span className="st-bad">{l.problem}</span> : <Pill tone="ok">{l.known ? 'Changed' : 'New'}</Pill>) },
              ]}
            />
          </Panel>
        )}
      </div>
    </Drawer>
  )
}
