import { Fragment, useMemo, useState } from 'react'
import type { PermissionRow, RoleInput, RoleRow } from '@/api/setup'
import { call, fieldError, useApi, useSend } from '@/app/api'
import { Button, Checkbox, Drawer, Icon, Note, Page, Panel, Skeleton, TextField, confirm, count } from '@/ui'
import { many } from './parts.tsx'

const byGroup = (list: PermissionRow[]) => {
  const out = new Map<string, PermissionRow[]>()
  for (const p of list) out.set(p.group, [...(out.get(p.group) ?? []), p])
  return [...out]
}

export default function Roles() {
  const roles = useApi<RoleRow[]>('setup/roles')
  const all = useApi<PermissionRow[]>('setup/roles/permissions')
  const [open, setOpen] = useState<{ row: RoleRow | null; from?: RoleRow } | null>(null)
  const groups = useMemo(() => byGroup(all.data ?? []), [all.data])
  const failed = roles.error ?? all.error
  return (
    <Page
      title="Roles"
      lead="What each kind of user may do. Which units they see is set for every user."
      actions={
        <Button kind="primary" icon="plus" disabled={!all.data} onClick={() => setOpen({ row: null })}>
          Add role
        </Button>
      }
    >
      {failed && !roles.data ? (
        <Note tone="absent">{failed.message}</Note>
      ) : (
        <Panel flush>
          <div className="st-matrix" tabIndex={0} role="region" aria-label="Permissions of each role">
            {!roles.data || !all.data ? (
              <div className="stack" style={{ padding: 18 }}>
                {Array.from({ length: 9 }, (_, i) => (
                  <Skeleton key={i} h={40} r={8} />
                ))}
              </div>
            ) : (
              <table>
                <thead>
                  <tr>
                    <th scope="col">May</th>
                    {roles.data.map((r) => (
                      <th key={r.id} scope="col">
                        <button type="button" className="st-role" onClick={() => setOpen({ row: r })} title={r.description ?? undefined}>
                          <b>{r.name}</b>
                          <span>{many(r.users, 'user')}</span>
                        </button>
                      </th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {groups.map(([group, list]) => (
                    <Fragment key={group}>
                      <tr className="st-group">
                        <th scope="rowgroup" colSpan={1}>
                          {group}
                        </th>
                        <td colSpan={roles.data!.length} />
                      </tr>
                      {list.map((p) => (
                        <tr key={p.key}>
                          <th scope="row">
                            {p.label}
                            <span>{p.help}</span>
                          </th>
                          {roles.data!.map((r) => (
                            <td key={r.id}>{r.permissions.includes(p.key) ? <Icon name="check" size={19} label={`${r.name}: yes`} /> : <span className="sr">no</span>}</td>
                          ))}
                        </tr>
                      ))}
                    </Fragment>
                  ))}
                </tbody>
              </table>
            )}
          </div>
        </Panel>
      )}
      {open && all.data && <Edit key={open.row?.id ?? `new-${open.from?.id ?? ''}`} row={open.row} from={open.from} all={all.data} onCopy={(from) => setOpen({ row: null, from })} onClose={() => setOpen(null)} />}
    </Page>
  )
}

function Edit({ row, from, all, onCopy, onClose }: { row: RoleRow | null; from?: RoleRow; all: PermissionRow[]; onCopy: (r: RoleRow) => void; onClose: () => void }) {
  const [start] = useState(() => ({ name: row?.name ?? (from ? `${from.name}, copy` : ''), description: row?.description ?? from?.description ?? '', permissions: row?.permissions ?? from?.permissions.filter((k) => all.find((p) => p.key === k)?.held) ?? [] }))
  const [form, setForm] = useState<RoleInput>(start)
  const has = new Set(form.permissions)
  const locked = !!row && !row.mayChange
  const fixed = locked || !!row?.isAdmin
  const save = useSend(() => call(row ? 'PUT' : 'POST', `setup/roles${row ? `/${row.id}` : ''}`, form), { areas: ['setup'], done: `${form.name} saved`, after: onClose })
  const remove = useSend(() => call('DELETE', `setup/roles/${row!.id}`), { areas: ['setup'], done: `${row?.name} deleted`, after: onClose })
  const toggle = (keys: string[], on: boolean) => setForm((f) => ({ ...f, permissions: on ? [...new Set([...(f.permissions ?? []), ...keys])] : (f.permissions ?? []).filter((k) => !keys.includes(k)) }))
  const dropped = from ? from.permissions.length - start.permissions.length : 0
  return (
    <Drawer
      open
      width={600}
      title={row ? row.name : 'Add role'}
      sub={row ? `${many(row.users, 'user')}, ${row.isAdmin ? 'everything' : many(row.permissions.length, 'permission')}` : undefined}
      onClose={onClose}
      dirty={!save.isSuccess && JSON.stringify(form) !== JSON.stringify(start)}
      onSubmit={() => !locked && save.mutate()}
      footer={
        <>
          {row && !row.isAdmin && !locked && row.users === 0 && (
            <Button kind="danger-quiet" className="st-left" busy={remove.isPending} onClick={async () => (await confirm({ title: `Delete the role ${row.name}?`, action: 'Delete', danger: true })) && remove.mutate()}>
              Delete
            </Button>
          )}
          {row && (
            <Button icon="copy" className={row.isAdmin || locked || row.users ? 'st-left' : undefined} onClick={() => onCopy(row)}>
              Copy
            </Button>
          )}
          <Button onClick={onClose}>{locked ? 'Close' : 'Cancel'}</Button>
          {!locked && (
            <Button kind="primary" submit busy={save.isPending}>
              Save
            </Button>
          )}
        </>
      }
    >
      <fieldset disabled={locked} className="stack" style={{ border: 0, padding: 0, margin: 0 }}>
        {locked && <Note tone="away" icon="lock-key">You can look at this role but not change it: it is your own, it allows more than yours, or users of other units have it. A copy is yours to change.</Note>}
        {row?.isAdmin && <Note>Administrators may do everything in every unit. This cannot be cut down.</Note>}
        {dropped > 0 && <Note tone="late">{many(dropped, 'permission')} left out, because you do not have {dropped === 1 ? 'it' : 'them'} yourself.</Note>}
        <TextField label="Name" value={form.name ?? ''} onChange={(name) => setForm({ ...form, name })} error={fieldError(save.error, 'name')} maxLength={80} autoFocus={!row} />
        <TextField label="Description" optional value={form.description ?? ''} onChange={(description) => setForm({ ...form, description })} error={fieldError(save.error, 'description')} maxLength={300} />
        {fieldError(save.error, 'permissions') && <Note tone="absent">{fieldError(save.error, 'permissions')}</Note>}
        <div className="st-rights">
          {byGroup(all).map(([group, list]) => {
            const mine = list.filter((p) => p.held).map((p) => p.key)
            const on = list.filter((p) => has.has(p.key)).length
            return (
              <section key={group}>
                <header>
                  <span>
                    {group} <span className="faint sm num">{on ? `${count(on)} of ${count(list.length)}` : ''}</span>
                  </span>
                  {!fixed && mine.length > 1 && (
                    <Button size="sm" kind="quiet" onClick={() => toggle(mine, !mine.every((k) => has.has(k)))}>
                      {mine.every((k) => has.has(k)) ? 'None' : 'All'}
                    </Button>
                  )}
                </header>
                {list.map((p) => (
                  <div key={p.key} className="st-right">
                    <Checkbox checked={has.has(p.key)} disabled={fixed || (!p.held && !has.has(p.key))} onChange={(v) => toggle([p.key], v)}>
                      <b>{p.label}</b>
                      <small>
                        {p.help}
                        {!p.held && !fixed && '. You do not have this yourself.'}
                      </small>
                    </Checkbox>
                  </div>
                ))}
              </section>
            )
          })}
        </div>
      </fieldset>
    </Drawer>
  )
}
