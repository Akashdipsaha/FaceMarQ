import { useEffect, useState } from 'react'
import { createPortal } from 'react-dom'
import type { Counted, ManyAccounts, ManyMade, ManyPreview, NewAccount, RoleRow, UserDetail, UserInput, UserPage, UserRow, UserState } from '@/api/setup'
import { type ApiError, call, fieldError, file, useApi, useChoices, useSend } from '@/app/api'
import { useSession } from '@/app/session'
import { today } from '@/lib/dates'
import { Button, Checkbox, Combobox, DateField, Dialog, Drawer, Empty, Icon, IconButton, Note, Page, Panel, Person, Pill, Segmented, SelectField, Skeleton, type Sort, Switch, Table, Tabs, TextField, type Tone, confirm, count, toast } from '@/ui'
import { Hint, PersonField, SearchBox, many, moment, people, saveText, useAddress, usePages, useUnits } from './parts.tsx'

const STATES: Record<UserState, { label: string; tone?: Tone }> = {
  Active: { label: 'Active', tone: 'ok' },
  NeverSignedIn: { label: 'Not used yet', tone: 'holiday' },
  Locked: { label: 'Locked', tone: 'late' },
  Expired: { label: 'Expired', tone: 'miss' },
  Disabled: { label: 'Disabled' },
}

export default function Users() {
  const a = useAddress()
  const units = useUnits()
  const roles = useApi<RoleRow[]>('setup/roles').data
  const state = (Object.keys(STATES) as UserState[]).find((s) => s === a.get('state')) ?? null
  const sort: Sort = { key: a.get('sort') ?? 'name', desc: a.get('desc') === 'true' }
  const list = usePages<UserPage>('setup/users', { q: a.get('q'), role: a.ids('role'), unit: a.ids('unit'), state, sort: sort.key, desc: sort.desc })
  const rows = list.rows as UserRow[] | undefined
  const c = list.first?.counts
  const [open, setOpen] = useState<number | 'new' | null>(null)
  const [several, setSeveral] = useState(false)
  const [made, setMade] = useState<NewAccount | null>(null)
  const filtered = !!(a.get('q') || a.ids('role').length || a.ids('unit').length || state)
  return (
    <Page
      title="Users"
      lead="Who can sign in, and what they see."
      actions={
        <>
          <Button icon="users-three" disabled={!roles} onClick={() => setSeveral(true)}>
            For many people
          </Button>
          <Button kind="primary" icon="user-plus" disabled={!roles} onClick={() => setOpen('new')}>
            Add user
          </Button>
        </>
      }
    >
      <div className="filters">
        <SearchBox placeholder="Name, user name or number" />
        <div style={{ width: 180 }}>
          <Combobox multiple size="sm" aria-label="Roles" allLabel="All roles" noun="roles" options={(roles ?? []).map((r) => ({ value: r.id, label: r.name }))} value={a.ids('role')} onChange={(role) => a.set({ role })} />
        </div>
        <div style={{ width: 190 }}>
          <Combobox multiple size="sm" aria-label="Units" allLabel="All units" noun="units" options={units} value={a.ids('unit')} onChange={(unit) => a.set({ unit })} />
        </div>
        <Segmented
          label="State"
          value={state ?? 'All'}
          onChange={(s) => a.set({ state: s === 'All' ? null : s })}
          options={[
            { value: 'All' as const, label: 'All', count: c?.all },
            { value: 'Active' as const, label: 'Active', count: c?.active },
            { value: 'NeverSignedIn' as const, label: 'Not used yet', count: c?.neverSignedIn },
            { value: 'Disabled' as const, label: 'Disabled', count: c?.disabled },
            ...(c?.locked || state === 'Locked' ? [{ value: 'Locked' as const, label: 'Locked', count: c?.locked }] : []),
            ...(c?.expired || state === 'Expired' ? [{ value: 'Expired' as const, label: 'Expired', count: c?.expired }] : []),
          ]}
        />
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
            onRow={(r) => setOpen(r.id)}
            sort={sort}
            onSort={(s) => a.set({ sort: s.key === 'name' ? null : s.key, desc: s.desc ? 'true' : null })}
            onEnd={list.more}
            height="calc(100dvh - 260px)"
            caption="Users"
            columns={[
              { key: 'name', head: 'Name', phone: 'title', sortBy: () => 0, cell: (r) => <Person name={r.displayName} src={file(r.employee?.photoId)} sub={r.employee ? `${r.employee.empNo}${r.employee.left ? ', has left' : ''}` : 'Not linked to a person'} /> },
              { key: 'login', head: 'User name', width: 170, sortBy: () => 0, cell: (r) => <span className="truncate">{r.name}</span> },
              { key: 'role', head: 'Role', width: 160, sortBy: () => 0, cell: (r) => (r.isAdmin ? <Pill tone="brand">{r.role}</Pill> : r.role) },
              { key: 'units', head: 'Sees', width: 210, cell: (r) => <span className="truncate">{sees(r)}</span> },
              { key: 'last', head: 'Last sign-in', width: 170, sortBy: () => 0, cell: (r) => (r.lastSignIn ? <span className="nowrap">{moment(r.lastSignIn)}</span> : <span className="faint">Never</span>) },
              { key: 'state', head: 'State', width: 130, phone: 'end', cell: (r) => <Pill tone={STATES[r.state].tone}>{STATES[r.state].label}</Pill> },
            ]}
            empty={
              <Empty icon="user-gear" title={filtered ? 'Nobody matches' : 'No users yet'}>
                {filtered ? 'Change or clear the filters.' : 'Add the first user, or make accounts for many people at once.'}
              </Empty>
            }
          />
        </Panel>
      )}
      {open && roles && <Account key={open} id={open === 'new' ? null : open} roles={roles} onClose={() => setOpen(null)} onMade={setMade} />}
      {several && roles && <Several roles={roles} onClose={() => setSeveral(false)} />}
      {made && <Secret account={made} onClose={() => setMade(null)} />}
    </Page>
  )
}

const sees = (r: UserRow) => (r.isAdmin ? 'Everything' : r.units.length ? r.units.map((u) => u.name + (u.withSubUnits ? ' and below' : '')).join(', ') : r.employee ? 'Own data only' : 'Nothing yet')

/* ----------------------------------------------------------------------------- one account */

function Account({ id, roles, onClose, onMade }: { id: number | null; roles: RoleRow[]; onClose: () => void; onMade: (a: NewAccount) => void }) {
  const { data, error } = useApi<UserDetail>(id ? `setup/users/${id}` : null, {}, { keep: false })
  const [tab, setTab] = useState<'account' | 'devices' | 'history'>('account')
  if (id && !data)
    return (
      <Drawer open title={error ? 'User' : ' '} width={600} onClose={onClose}>
        {error ? <Note tone="absent">{error.message}</Note> : <Skeleton h={420} r={12} />}
      </Drawer>
    )
  return <Form key={id ?? 'new'} detail={data ?? null} roles={roles} tab={tab} setTab={setTab} onClose={onClose} onMade={onMade} />
}

function Form({ detail, roles, tab, setTab, onClose, onMade }: { detail: UserDetail | null; roles: RoleRow[]; tab: 'account' | 'devices' | 'history'; setTab: (t: 'account' | 'devices' | 'history') => void; onClose: () => void; onMade: (a: NewAccount) => void }) {
  const me = useSession()
  const user = detail?.user ?? null
  const own = user?.id === me.userId
  const units = useUnits()
  const [start] = useState<UserInput>(() => ({
    name: user?.name ?? '',
    displayName: user?.displayName ?? '',
    roleId: user?.roleId ?? 0,
    employeeId: user?.employee?.id ?? null,
    units: user?.units.map((u) => ({ unitId: u.unitId, withSubUnits: u.withSubUnits })) ?? [],
    disabled: user?.disabled ?? false,
    validUntil: user?.validUntil ?? null,
  }))
  const [form, setForm] = useState(start)
  const set = (x: Partial<UserInput>) => setForm((f) => ({ ...f, ...x }))
  const locked = !!user && !user.mayChange
  const role = roles.find((r) => r.id === form.roleId)
  const save = useSend(() => call<NewAccount | undefined>(user ? 'PUT' : 'POST', `setup/users${user ? `/${user.id}` : ''}`, form), {
    areas: ['setup'],
    done: user ? `${form.displayName} saved` : undefined,
    after: (r) => {
      onClose()
      if (r) onMade(r)
    },
  })
  const reset = useSend(() => call<NewAccount>('POST', `setup/users/${user!.id}/password`), {
    areas: ['setup'],
    after: (r) => {
      onClose()
      onMade(r)
    },
  })
  const unlock = useSend(() => call('POST', `setup/users/${user!.id}/unlock`), { areas: ['setup'], done: `${user?.displayName} can sign in again` })
  const out = useSend((device: string | null) => call<Counted>('POST', `setup/users/${user!.id}/sign-out${device ? `?device=${device}` : ''}`), { areas: ['setup'], done: (r) => `Signed out from ${many(r.count, 'device')}` })
  const wrong = (f: string) => fieldError(save.error, f)
  const chosen = form.units ?? []
  const nameOf = (u: number) => units.find((x) => x.value === u)?.label ?? user?.units.find((x) => x.unitId === u)?.name ?? 'Unit'
  const others = detail?.sessions.filter((s) => !s.own) ?? []
  return (
    <Drawer
      open
      width={600}
      title={user ? user.displayName : 'Add user'}
      sub={user ? `${user.name}, ${user.role}` : 'The password is made for you and shown once.'}
      onClose={onClose}
      dirty={!save.isSuccess && !reset.isSuccess && JSON.stringify(form) !== JSON.stringify(start)}
      onSubmit={async () => {
        if (locked) return
        if (role?.isAdmin && !user?.isAdmin && !(await confirm({ title: `Make ${form.displayName || 'this user'} an administrator?`, body: `Administrators see and change everything in every company and unit. They can also add and remove other administrators, you too.${user ? ' For safety, this user is signed out everywhere and gets a new password, which you see next. Reports they had sent by e-mail are switched off until somebody checks who receives them.' : ''}`, action: 'Make administrator' }))) return
        save.mutate()
      }}
      footer={
        <>
          {user && !locked && !own && (
            <Button
              className="st-left"
              icon="key"
              busy={reset.isPending}
              onClick={async () => (await confirm({ title: `New password for ${user.displayName}?`, body: 'The old one stops working, and all devices are signed out.', action: 'Make a new password' })) && reset.mutate()}
            >
              New password
            </Button>
          )}
          <Button onClick={onClose}>{locked ? 'Close' : 'Cancel'}</Button>
          {!locked && (
            <Button kind="primary" submit busy={save.isPending}>
              {user ? 'Save' : 'Add user'}
            </Button>
          )}
        </>
      }
    >
      <div className="stack">
        {user && (
          <Tabs
            label="User"
            value={tab}
            onChange={setTab}
            tabs={[
              { value: 'account', label: 'Account' },
              { value: 'devices', label: 'Signed in', count: detail!.sessions.length },
              { value: 'history', label: 'History' },
            ]}
          />
        )}
        {locked && <Note tone="away" icon="lock-key">{own ? 'This is your own account. Ask an administrator to change it.' : 'This user may do more than you, so you cannot change the account.'}</Note>}
        {user?.state === 'Locked' && (
          <Note
            tone="late"
            action={
              !locked && (
                <Button size="sm" busy={unlock.isPending} onClick={() => unlock.mutate()}>
                  Unlock
                </Button>
              )
            }
          >
            Locked for a while after too many wrong passwords.
          </Note>
        )}
        {tab === 'account' ? (
          <fieldset disabled={locked} className="stack st-form" style={{ border: 0, padding: 0, margin: 0 }}>
            <PersonField
              label="Person"
              hint="For self-service and requests. Leave empty for somebody who does not punch here."
              value={form.employeeId}
              name={user?.employee?.name}
              error={wrong('employeeId')}
              onChange={(employeeId, p) => set({ employeeId, ...(p && !user ? { displayName: form.displayName || p.name, name: form.name || p.empNo.toLowerCase() } : {}) })}
            />
            <div className="fields">
              <TextField label="Name" value={form.displayName ?? ''} onChange={(displayName) => set({ displayName })} error={wrong('displayName')} />
              <TextField label="User name" hint="For signing in" autoComplete="off" value={form.name ?? ''} onChange={(name) => set({ name })} error={wrong('name')} />
            </div>
            <SelectField
              label="Role"
              value={form.roleId || null}
              disabled={own || locked}
              onChange={(roleId) => set({ roleId })}
              options={roles.filter((r) => r.mayGive || r.id === user?.roleId).map((r) => ({ value: r.id, label: r.name }))}
              hint={own ? 'Another administrator can change it' : (role?.description ?? 'What the user may do')}
              error={wrong('roleId')}
            />
            <h3>Units</h3>
            {role?.isAdmin ? (
              <Hint>Administrators see every company and unit. There can be several, and only they can add another one.</Hint>
            ) : (
              <>
                {chosen.length > 0 ? (
                  <ul className="st-grants">
                    {chosen.map((g) => (
                      <li key={g.unitId}>
                        <b className="grow truncate">{nameOf(g.unitId)}</b>
                        <Checkbox checked={g.withSubUnits} onChange={(withSubUnits) => set({ units: chosen.map((x) => (x.unitId === g.unitId ? { ...x, withSubUnits } : x)) })}>
                          and everything below
                        </Checkbox>
                        <IconButton size="sm" icon="x" label={`Take ${nameOf(g.unitId)} away`} onClick={() => set({ units: chosen.filter((x) => x.unitId !== g.unitId) })} />
                      </li>
                    ))}
                  </ul>
                ) : (
                  <Hint>{form.employeeId ? 'Without a unit the user sees only their own attendance and requests.' : 'Without a unit the user sees nothing.'}</Hint>
                )}
                <Combobox aria-label="Add a unit" placeholder="Add a unit" icon="plus" options={units.filter((u) => !chosen.some((g) => g.unitId === u.value))} value={null} onChange={(u) => u && set({ units: [...chosen, { unitId: u, withSubUnits: true }] })} error={wrong('units')} />
              </>
            )}
            <h3>Access</h3>
            <div className="st-short">
              <DateField label="Valid until" optional hint="Useful for contractors and auditors" min={today()} value={form.validUntil} onChange={(validUntil) => set({ validUntil })} error={wrong('validUntil')} />
            </div>
            {user && !own && <Switch label="Disabled" hint="The user cannot sign in, and is signed out everywhere" checked={form.disabled} onChange={(disabled) => set({ disabled })} />}
            {wrong('disabled') && <Note tone="absent">{wrong('disabled')}</Note>}
          </fieldset>
        ) : tab === 'devices' ? (
          detail!.sessions.length ? (
            <>
              <ul className="st-devices">
                {detail!.sessions.map((s) => (
                  <li key={s.ref}>
                    <Icon name={/phone|android|mobile/i.test(s.browser ?? '') ? 'device-mobile' : 'desktop'} size={22} />
                    <span className="st-two grow">
                      <b>{device(s.browser)}</b>
                      <span>
                        {s.own ? 'This device' : `Used ${moment(s.lastSeen)}`}
                        {s.address && `, ${s.address}`}
                      </span>
                    </span>
                    {!s.own && !locked && (
                      <Button size="sm" kind="quiet" onClick={() => out.mutate(s.ref)}>
                        Sign out
                      </Button>
                    )}
                  </li>
                ))}
              </ul>
              {others.length > 1 && !locked && (
                <div>
                  <Button icon="sign-out" busy={out.isPending} onClick={() => out.mutate(null)}>
                    Sign out everywhere
                  </Button>
                </div>
              )}
            </>
          ) : (
            <Empty icon="desktop" title="Not signed in">No device is signed in with this account.</Empty>
          )
        ) : detail!.signIns.length ? (
          <ul className="st-devices">
            {detail!.signIns.map((s) => (
              <li key={s.id}>
                <Icon name={s.succeeded ? 'check-circle' : 'x-circle'} size={22} fill style={{ color: s.succeeded ? 'var(--ok)' : 'var(--absent)' }} />
                <span className="st-two grow">
                  <b>{s.succeeded ? 'Signed in' : 'Wrong password, or not allowed'}</b>
                  <span>
                    {moment(s.at)}
                    {s.address && `, ${s.address}`}
                  </span>
                </span>
              </li>
            ))}
          </ul>
        ) : (
          <Empty icon="sign-in" title="No sign-in yet">Attempts to sign in with this account appear here.</Empty>
        )}
      </div>
    </Drawer>
  )
}

function device(agent: string | null) {
  if (!agent) return 'Unknown device'
  if (agent.length < 40 && !agent.includes('Mozilla')) return agent
  const browser = /Edg/.test(agent) ? 'Edge' : /Firefox/.test(agent) ? 'Firefox' : /Chrome/.test(agent) ? 'Chrome' : /Safari/.test(agent) ? 'Safari' : 'Browser'
  const on = /Android/.test(agent) ? 'Android' : /iPhone|iPad/.test(agent) ? 'iPhone or iPad' : /Windows/.test(agent) ? 'Windows' : /Mac OS/.test(agent) ? 'Mac' : /Linux/.test(agent) ? 'Linux' : ''
  return on ? `${browser} on ${on}` : browser
}

/* -------------------------------------------------------------------------- the password */

const copy = (text: string) =>
  (navigator.clipboard ? navigator.clipboard.writeText(text) : Promise.reject()).then(
    () => toast.ok('Copied'),
    () => toast.error('The browser does not allow copying. Select the text and press Ctrl C.'),
  )

function Secret({ account, onClose }: { account: NewAccount; onClose: () => void }) {
  return (
    <Dialog
      open
      title={`Password for ${account.displayName}`}
      onClose={onClose}
      footer={
        <>
          <Button icon="copy" onClick={() => void copy(`User name: ${account.name}\nPassword: ${account.password}\n${location.origin}`)}>
            Copy
          </Button>
          <Button kind="primary" onClick={onClose}>
            Done
          </Button>
        </>
      }
    >
      <div className="stack">
        <div className="st-secret">
          <span className="muted">{account.name}</span>
          <code>{account.password}</code>
        </div>
        <p className="muted">Give it to the user now. It is shown only once. The user chooses a new one at the first sign-in.</p>
      </div>
    </Dialog>
  )
}

/* -------------------------------------------------------------------- many accounts at once */

function Several({ roles, onClose }: { roles: RoleRow[]; onClose: () => void }) {
  const units = useUnits()
  const lists = useChoices()
  const can = roles.filter((r) => r.mayGive && !r.isAdmin)
  // the role with the fewest rights is what most people need
  const least = [...can].sort((a, b) => a.permissions.length - b.permissions.length)[0]
  const [form, setForm] = useState<ManyAccounts>({ unitIds: [], departmentIds: [], categoryIds: [], roleId: least?.id ?? 0, nameFrom: 'EmployeeNumber', ownUnit: false, validUntil: null })
  const set = (x: Partial<ManyAccounts>) => setForm((f) => ({ ...f, ...x }))
  const key = JSON.stringify(form)
  const [seen, setSeen] = useState<{ key: string; data?: ManyPreview; error?: ApiError }>()
  useEffect(() => {
    call<ManyPreview>('POST', 'setup/users/many/check', JSON.parse(key)).then(
      (data) => setSeen({ key, data }),
      (error: ApiError) => setSeen({ key, error }),
    )
  }, [key])
  const now = seen?.key === key ? seen : undefined
  const p = now?.data
  const [made, setMade] = useState<ManyMade | null>(null)
  const [kept, setKept] = useState(false)
  const make = useSend(() => call<ManyMade>('POST', 'setup/users/many', form), { areas: ['setup'], after: setMade })
  const wrong = (f: string) => fieldError(make.error, f) ?? (now?.error?.field === f ? now.error.message : undefined)
  const leave = async () => {
    if (made && !kept && !(await confirm({ title: 'Close without keeping the passwords?', body: 'They cannot be shown again. You would have to make a new one for each user.', action: 'Close anyway', danger: true }))) return
    onClose()
  }
  if (made) {
    const cell = (s: string) => `"${(/^[=+\-@]/.test(s) ? `'${s}` : s).replaceAll('"', '""')}"`
    return (
      <>
        <Dialog
          open
          width={680}
          title={`${many(made.accounts.length, 'account')} made`}
          onClose={() => void leave()}
          footer={
            <>
              <Button
                icon="printer"
                onClick={() => {
                  setKept(true)
                  window.print()
                }}
              >
                Print slips
              </Button>
              <Button
                icon="download-simple"
                onClick={() => {
                  setKept(true)
                  saveText(`accounts ${today()}.csv`, ['Employee number,Name,User name,Password', ...made.accounts.map((x) => [x.empNo ?? '', x.displayName, x.name, x.password].map(cell).join(','))].join('\r\n'))
                }}
              >
                Save as file
              </Button>
              <Button kind="primary" onClick={() => void leave()}>
                Done
              </Button>
            </>
          }
        >
          <div className="stack">
            <Note tone="late">The passwords are shown only now. Print the slips or save the file, and delete it when everybody has theirs.</Note>
            {made.left > 0 && <Note>{people(made.left)} more fit your choice. Start again to make the next accounts.</Note>}
            <Panel flush>
              <Table
                dense
                height={320}
                rows={made.accounts}
                rowKey={(x) => x.id}
                columns={[
                  { key: 'name', head: 'Name', phone: 'title', cell: (x) => <b>{x.displayName}</b> },
                  { key: 'login', head: 'User name', width: 170, cell: (x) => x.name },
                  { key: 'password', head: 'Password', width: 190, cell: (x) => <code>{x.password}</code> },
                ]}
              />
            </Panel>
          </div>
        </Dialog>
        {createPortal(
          <div className="st-slips" aria-hidden>
            {made.accounts.map((x) => (
              <div key={x.id}>
                <b>{x.displayName}</b>
                {x.empNo && `, ${x.empNo}`}
                <br />
                Address: {location.origin}
                <br />
                User name: <code>{x.name}</code>
                <br />
                Password: <code>{x.password}</code>
              </div>
            ))}
          </div>,
          document.body,
        )}
      </>
    )
  }
  const n = p ? Math.min(p.ready, p.atOnce) : 0
  return (
    <Dialog
      open
      width={620}
      title="Accounts for many people"
      onClose={onClose}
      onSubmit={() => n > 0 && make.mutate()}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button kind="primary" submit disabled={!n} busy={make.isPending}>
            {n ? `Make ${many(n, 'account')}` : 'Make accounts'}
          </Button>
        </>
      }
    >
      <div className="stack">
        <p className="muted">Everybody who works here and has no account yet gets one, with a password of their own.</p>
        <div className="fields">
          <Combobox multiple label="Units" allLabel="All units" noun="units" options={units} value={form.unitIds ?? []} onChange={(unitIds) => set({ unitIds })} error={wrong('unitIds')} />
          <Combobox multiple label="Departments" allLabel="All departments" noun="departments" options={(lists?.departments ?? []).map((d) => ({ value: d.id, label: d.name }))} value={form.departmentIds ?? []} onChange={(departmentIds) => set({ departmentIds })} />
          <SelectField label="Role" value={form.roleId || null} onChange={(roleId) => set({ roleId })} options={can.map((r) => ({ value: r.id, label: r.name }))} error={wrong('roleId')} />
          <SelectField
            label="User name from"
            value={form.nameFrom}
            onChange={(nameFrom) => set({ nameFrom })}
            options={[
              { value: 'EmployeeNumber', label: 'Employee number' },
              { value: 'Email', label: 'E-mail address' },
            ]}
          />
          <DateField label="Valid until" optional min={today()} value={form.validUntil} onChange={(validUntil) => set({ validUntil })} error={wrong('validUntil')} />
        </div>
        <Switch label="May see their unit" hint="Off: only their own attendance and requests" checked={form.ownUnit} onChange={(ownUnit) => set({ ownUnit })} />
        <div className="st-effect" aria-live="polite">
          {p && (
            <Note tone={p.ready ? 'ok' : 'away'}>
              {p.ready ? `${people(p.ready)} will get an account${p.ready > p.atOnce ? `, the first ${count(p.atOnce)} now` : ''}.` : p.people ? 'Nobody here can get an account this way.' : 'Everybody here has an account already.'}
              {p.skipped.length > 0 && ` ${p.skipped.length >= 200 ? 'More than 200' : count(p.skipped.length)} cannot: ${p.skipped[0]!.reason.toLowerCase()} (${p.skipped[0]!.name}${p.skipped.length > 1 ? ' and others' : ''}).`}
            </Note>
          )}
          {now?.error && !now.error.field && <Note tone="absent">{now.error.message}</Note>}
        </div>
      </div>
    </Dialog>
  )
}
