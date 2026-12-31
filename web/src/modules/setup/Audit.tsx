import { useState } from 'react'
import type { AuditChange, AuditChoices, AuditRow, SignInRow } from '@/api/setup'
import { url, useApi } from '@/app/api'
import { useSession } from '@/app/session'
import { addDays, today } from '@/lib/dates'
import { Button, Checkbox, Empty, Icon, Note, Page, Panel, Pill, type Range, RangeField, SelectField, Table, Tabs, Tag, count } from '@/ui'
import { PersonField, SearchBox, clock, moment, useAddress, usePages } from './parts.tsx'

type Paged<T> = { rows: T[]; total: number }
const FEW = 4

export default function Audit() {
  const a = useAddress()
  const me = useSession()
  const signIns = me.can('setup.users') && a.get('tab') === 'signins'
  return (
    <Page title="Audit trail" lead="Who changed what, and when. Entries cannot be changed or deleted.">
      {me.can('setup.users') && (
        <Tabs
          label="Audit trail"
          value={signIns ? 'signins' : 'changes'}
          onChange={(t) => a.set({ tab: t === 'changes' ? null : t, q: null })}
          tabs={[
            { value: 'changes', label: 'Changes' },
            { value: 'signins', label: 'Sign-ins' },
          ]}
        />
      )}
      {signIns ? <SignIns key="s" /> : <Changes key="c" />}
    </Page>
  )
}

function Period() {
  const a = useAddress()
  const value: Range = { from: a.get('from') ?? addDays(today(), -29), to: a.get('to') ?? today() }
  return a.get('from') ? (
    <span className="row" style={{ gap: 4 }}>
      <RangeField size="sm" value={value} onChange={(r) => a.set({ from: r.from, to: r.to })} />
      <Button size="sm" kind="quiet" onClick={() => a.set({ from: null, to: null })}>
        Any time
      </Button>
    </span>
  ) : (
    <Button size="sm" icon="calendar" onClick={() => a.set({ from: value.from, to: value.to })}>
      Any time
    </Button>
  )
}

function Changes() {
  const a = useAddress()
  const { data: lists } = useApi<AuditChoices>('setup/audit/choices')
  const person = a.ids('person')[0] ?? null
  const q = { q: a.get('q'), person, user: a.ids('user')[0], kind: a.get('kind'), action: a.get('action'), from: a.get('from'), to: a.get('to') }
  const list = usePages<Paged<AuditRow>>('setup/audit', q, 60, 60_000)
  const rows = list.rows as AuditRow[] | undefined
  const any = Object.values(q).some(Boolean)
  return (
    <>
      <div className="filters">
        <SearchBox key={any ? 'q' : 'none'} placeholder="Words in the entry" width={200} />
        <div style={{ width: 210 }}>
          <PersonField key={person ?? 0} size="sm" value={person} name={a.get('name') ?? undefined} placeholder="About a person" onChange={(id, p) => a.set({ person: id, name: p?.name ?? null })} />
        </div>
        <SelectField size="sm" aria-label="User" value={q.user ?? 0} onChange={(u) => a.set({ user: u || null })} options={[{ value: 0, label: 'By anybody' }, ...(lists?.users ?? []).map((u) => ({ value: u.id, label: u.name }))]} />
        <SelectField size="sm" aria-label="Kind" value={q.kind ?? ''} onChange={(kind) => a.set({ kind })} options={[{ value: '', label: 'Everything' }, ...(lists?.kinds ?? []).map((k) => ({ value: k.kind, label: k.name }))]} />
        <SelectField size="sm" aria-label="Action" value={q.action ?? ''} onChange={(action) => a.set({ action })} options={[{ value: '', label: 'All actions' }, ...(lists?.actions ?? []).map((k) => ({ value: k, label: k }))]} />
        <Period />
        {any && (
          <Button size="sm" kind="quiet" onClick={() => a.set({ q: null, person: null, name: null, user: null, kind: null, action: null, from: null, to: null })}>
            Clear filters
          </Button>
        )}
      </div>
      {list.error && !rows ? (
        <Note tone="absent">{list.error.message}</Note>
      ) : (
        <Panel
          flush
          title={list.total != null ? `${count(list.total)} entries` : 'Entries'}
          actions={
            <Button size="sm" icon="download-simple" href={url('setup/audit/export', q)} disabled={!list.total}>
              Excel
            </Button>
          }
        >
          <Table
            rows={rows}
            loading={list.loading}
            stale={list.stale}
            rowKey={(r) => r.id}
            onEnd={list.more}
            height="calc(100dvh - 330px)"
            caption="Audit trail"
            columns={[
              {
                key: 'at',
                head: 'When',
                width: 130,
                cell: (r) => (
                  <span className="st-two">
                    <b className="num">{clock(r.at)}</b>
                    <span className="nowrap">{moment(r.at).split(',')[0]}</span>
                  </span>
                ),
              },
              {
                key: 'who',
                head: 'Who',
                width: 180,
                cell: (r) => (
                  <span className="st-two">
                    <span className="ink truncate">{r.userName}</span>
                    {r.address && <span className="num">{r.address}</span>}
                  </span>
                ),
              },
              { key: 'what', head: 'What', phone: 'title', cell: (r) => <Entry row={r} /> },
              { key: 'kind', head: 'Kind', width: 160, phone: 'hide', cell: (r) => <Tag>{r.what}</Tag> },
            ]}
            empty={
              <Empty icon="clock-counter-clockwise" title={any ? 'Nothing matches' : 'Nothing has happened yet'}>
                {any ? 'Change or clear the filters.' : 'Every change of people, days, terminals and settings will appear here.'}
              </Empty>
            }
          />
        </Panel>
      )}
    </>
  )
}

function Entry({ row }: { row: AuditRow }) {
  const [all, setAll] = useState(false)
  const shown = all ? row.changes : row.changes.slice(0, FEW)
  return (
    <div className="st-trail">
      <span>
        <b>{row.action}</b> {row.title.toLowerCase().startsWith(row.what) ? row.what + row.title.slice(row.what.length) : row.title}
      </span>
      {shown.length > 0 && (
        <ul>
          {shown.map((c, i) => (
            <li key={i}>
              {c.field}: <Change c={c} />
            </li>
          ))}
        </ul>
      )}
      {row.changes.length > FEW && (
        <span data-stop>
          <button type="button" className="link sm" onClick={(e) => (e.stopPropagation(), setAll(!all))}>
            {all ? 'Show less' : `Show ${count(row.changes.length - FEW)} more`}
          </button>
        </span>
      )}
    </div>
  )
}

const Change = ({ c }: { c: AuditChange }) =>
  c.before != null && c.after != null ? (
    <>
      <del>{c.before}</del>
      <Icon name="arrow-right" size={14} label="to" />
      <ins>{c.after}</ins>
    </>
  ) : c.after != null ? (
    <ins>{c.after}</ins>
  ) : (
    <>
      <del>{c.before}</del> <span className="faint">removed</span>
    </>
  )

function SignIns() {
  const a = useAddress()
  const failed = a.get('failed') === 'true'
  const list = usePages<Paged<SignInRow>>('setup/audit/sign-ins', { q: a.get('q'), failed, from: a.get('from'), to: a.get('to') }, 60, 60_000)
  return (
    <>
      <div className="filters">
        <SearchBox placeholder="User name or address" />
        <Period />
        <Checkbox checked={failed} onChange={(on) => a.set({ failed: on ? 'true' : null })}>
          Only refused
        </Checkbox>
        <span className="spacer" />
        <span className="faint sm num">{list.total != null && `${count(list.total)} sign-ins`}</span>
      </div>
      <Panel flush>
        <Table
          rows={list.rows as SignInRow[] | undefined}
          loading={list.loading}
          stale={list.stale}
          rowKey={(r) => r.id}
          onEnd={list.more}
          height="calc(100dvh - 300px)"
          caption="Sign-ins"
          columns={[
            { key: 'at', head: 'When', width: 200, cell: (r) => <span className="nowrap num">{moment(r.at)}</span> },
            { key: 'name', head: 'User name', phone: 'title', cell: (r) => (r.name ? <b>{r.name}</b> : <span className="faint">Left empty</span>) },
            { key: 'address', head: 'Address', width: 200, cell: (r) => <span className="num">{r.address ?? '–'}</span> },
            { key: 'state', head: 'Result', width: 150, phone: 'end', cell: (r) => <Pill tone={r.succeeded ? 'ok' : 'absent'}>{r.succeeded ? 'Signed in' : 'Refused'}</Pill> },
          ]}
          empty={<Empty icon="sign-in" title="No sign-in found">Change the filters to see more.</Empty>}
        />
      </Panel>
    </>
  )
}
