import { useMemo, useState } from 'react'
import type { SendInput, SendPersonRow, SendResult, SendWhat, TerminalList } from '@/api/terminals'
import { call, file, url, useApi, useSend } from '@/app/api'
import { useListChoices } from '@/app/focus'
import { BulkBar, Button, Combobox, Empty, Icon, Note, Page, Panel, Person, Search, Segmented, Table, confirm, count } from '@/ui'
import { LinkOff, Pager, Retry, useAddress, useFresh, useSlow } from './parts'
import { familyShort, people, plural, sentWords, unitTree } from './words'

type Found = { rows: SendPersonRow[]; total: number }
type Need = 'all' | 'missing' | 'face' | 'none'

export default function Send() {
  const at = useAddress()
  useFresh()
  const choices = useListChoices()
  const list = useApi<TerminalList>('terminals')
  const terminals = useMemo(() => (list.data?.terminals ?? []).filter((t) => t.family !== 'Kiosk' && t.state !== 'Retired'), [list.data])
  const [q, setQ] = useSlow(at.text('q'), (v) => at.set({ q: v }))
  const [picked, setPicked] = useState<Set<string | number>>(() => new Set(at.numbers('person')))
  const chosen = at.numbers('terminals').filter((id) => !list.data || terminals.some((t) => t.id === id))
  const [unit, department, need] = [at.number('unit'), at.number('department'), (at.text('need') || 'all') as Need]
  const params = { q: at.text('q'), unit, department, need: need === 'all' ? null : need, terminals: chosen }
  const found = useApi<Found>('terminals/send/people', { ...params, page: at.page || null })
  const everybody = useSend(() => call<number[]>('GET', url('terminals/send/people', { ...params, ids: true })), { after: (ids) => setPicked(new Set([...picked, ...ids])) })
  const send = useSend((what: SendWhat) => call<SendResult>('POST', 'terminals/send', { employees: [...picked].map(Number), terminals: chosen, what } satisfies SendInput), {
    areas: ['terminals'],
    done: (r, what) => (what === 'Remove' ? (r.jobs ? `${plural(r.jobs, 'removal')} queued.` : 'None of them is on these terminals.') : sentWords(r)),
    after: () => setPicked(new Set()),
  })
  const kinds = new Set(terminals.filter((t) => chosen.includes(t.id)).map((t) => t.family))
  const names = terminals.filter((t) => chosen.includes(t.id)).map((t) => t.name)
  const total = found.data?.total ?? 0
  const all = found.data?.rows.length ? found.data.rows.every((p) => picked.has(p.id)) : false

  return (
    <Page title="Send people" lead="New people, faces and leavers are handled by themselves. Use this page to send someone at once, to another terminal, or to see who is missing.">
      <LinkOff link={list.data?.link} />
      <Panel title="1. Choose terminals" sub={chosen.length ? names.join(', ') : 'The list below then shows who is on them.'}>
        {list.data && terminals.length === 0 ? (
          <Empty icon="device-tablet" title="No terminals to send to" action={<Button to="/terminals">Open terminals</Button>}>
            Tablets, phones and PCs with FaceMarQ keep themselves up to date.
          </Empty>
        ) : (
          <div className="row wrap">
            <Combobox className="tm-pick" aria-label="Terminals" multiple noun="terminals" options={terminals.map((t) => ({ value: t.id, label: t.name, hint: `${t.unit}, ${familyShort[t.family]}` }))} value={chosen} onChange={(v) => at.set({ terminals: v })} placeholder="Choose terminals" loading={!list.data} />
            <Button kind="quiet" disabled={chosen.length === terminals.length} onClick={() => at.set({ terminals: terminals.map((t) => t.id) })}>
              Choose all {count(terminals.length)}
            </Button>
          </div>
        )}
      </Panel>
      <h2 className="tm-h2">2. Choose people</h2>
      <div className="filters tm-filters">
        <Search value={q} onChange={setQ} placeholder="Name or number" />
        {choices?.units.length !== 1 && (
          <Combobox aria-label="Unit" size="sm" clearable placeholder="All units" options={unitTree(choices?.units)} value={unit} onChange={(v) => at.set({ unit: v })} />
        )}
        <Combobox aria-label="Department" size="sm" clearable placeholder="All departments" options={(choices?.departments ?? []).map((d) => ({ value: d.id, label: d.name }))} value={department} onChange={(v) => at.set({ department: v })} />
      </div>
      <div className="tm-seg">
        <Segmented<Need>
          label="Who to show"
          value={need}
          onChange={(v) => at.set({ need: v === 'all' ? null : v })}
          options={[
            { value: 'all', label: 'Everybody' },
            { value: 'missing', label: 'Not on every terminal' },
            { value: 'face', label: 'Face missing there' },
            { value: 'none', label: 'No face stored' },
          ]}
        />
      </div>
      {(need === 'missing' || need === 'face') && !chosen.length && <Note>Choose terminals first. Then this shows who is missing on them.</Note>}
      {found.error && !found.data ? (
        <Retry error={found.error} again={() => void found.refetch()} />
      ) : (
        <Panel flush className="tm-rows tm-h204" foot={total > 100 ? <Pager page={at.page} total={total} onPage={(page) => at.set({ page })} /> : undefined}>
          {all && picked.size < total && (
            <div className="tm-all">
              {count(picked.size)} chosen.{' '}
              <Button kind="tint" size="sm" busy={everybody.isPending} onClick={() => everybody.mutate()}>
                Choose all {count(total)} in this list
              </Button>
            </div>
          )}
          <Table
            rows={found.data?.rows}
            rowKey={(p) => p.id}
            loading={!found.data}
            stale={found.isPlaceholderData}
            selected={picked}
            onSelect={setPicked}
            empty={<Empty icon="users-three" title={need === 'all' ? 'Nobody matches' : 'Nobody is missing'}>{need === 'all' ? 'Try another name or filter. People who have left or are blocked cannot be sent.' : 'Everything these terminals need is there.'}</Empty>}
            columns={[
              { key: 'name', head: 'Name', phone: 'title', cell: (p) => <Person name={p.name} sub={p.empNo} src={file(p.photoId)} /> },
              { key: 'unit', head: 'Unit', cell: (p) => <span className="tm-two"><span>{p.unit}</span>{p.department && <small>{p.department}</small>}</span> },
              { key: 'no', head: 'Terminal number', align: 'right', cell: (p) => (p.deviceNo == null ? <span className="tm-warn">None</span> : <span className="num">{p.deviceNo}</span>) },
              { key: 'face', head: 'Stored face', cell: (p) => <Stored p={p} fa={kinds.size ? kinds.has('Fa') : true} vf={kinds.size ? kinds.has('Vf') : true} /> },
              {
                key: 'on', head: chosen.length ? `On ${plural(chosen.length, 'terminal')}` : 'On these terminals',
                cell: (p) =>
                  !chosen.length ? (
                    <span className="faint">Choose terminals</span>
                  ) : (
                    <span className="tm-two">
                      <span>{p.on === chosen.length ? (chosen.length === 1 ? 'Yes' : 'On all') : p.on === 0 ? 'No' : `${p.on} of ${chosen.length}`}</span>
                      <small>{[p.waiting > 0 && `${p.waiting} on the way`, p.on > 0 && (p.withFace === p.on ? 'with face' : p.withFace === 0 ? 'without face' : `${p.withFace} with face`)].filter(Boolean).join(', ')}</small>
                    </span>
                  ),
              },
            ]}
          />
        </Panel>
      )}
      <BulkBar selected={picked} noun={picked.size === 1 ? 'person' : 'people'} onClear={() => setPicked(new Set())}>
        <Button
          kind="danger-quiet"
          icon="user-minus"
          disabled={!chosen.length || send.isPending}
          onClick={async () => {
            if (await confirm({ title: `Remove ${people(picked.size)} from ${plural(chosen.length, 'terminal')}?`, body: 'They can no longer punch there. They stay in FaceMarQ with all their punches, and are not sent there again by themselves.', action: `Remove ${people(picked.size)}`, danger: true })) send.mutate('Remove')
          }}
        >
          Remove
        </Button>
        <Button kind="quiet" icon="user" disabled={!chosen.length || send.isPending} onClick={() => send.mutate('NameOnly')}>
          Send name only
        </Button>
        <Button kind="primary" icon="paper-plane-tilt" disabled={!chosen.length} busy={send.isPending} onClick={() => send.mutate('Automatic')}>
          {chosen.length ? `Send to ${plural(chosen.length, 'terminal')}` : 'Choose terminals above'}
        </Button>
      </BulkBar>
    </Page>
  )
}

/** Faces only fit terminals of the same kind, so both are shown when both are chosen. */
function Stored({ p, fa, vf }: { p: SendPersonRow; fa: boolean; vf: boolean }) {
  const [yes, no] = [[fa && p.faFace && 'FA', vf && p.vfFace && 'VF'].filter(Boolean), [fa && !p.faFace && 'FA', vf && !p.vfFace && 'VF'].filter(Boolean)]
  return (
    <span className={`row ${yes.length ? '' : 'muted'}`} style={{ gap: 6 }}>
      <Icon name={yes.length ? 'check-circle' : 'x-circle'} size={18} fill={yes.length > 0} style={yes.length ? { color: 'var(--ok)' } : undefined} />
      {!yes.length ? 'None' : no.length ? `Only for ${yes[0]} terminals` : 'Yes'}
    </span>
  )
}
