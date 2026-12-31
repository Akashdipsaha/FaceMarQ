import { useDeferredValue, useEffect, useState } from 'react'
import { Link } from 'react-router'
import type { FacePersonRow, FaceState, FaceSummary } from '@/api/faces'
import { file, useApi } from '@/app/api'
import { useListChoices } from '@/app/focus'
import { Button, Combobox, count, Empty, Meter, Page, Panel, Person, Pill, Search, Table, Tabs } from '@/ui'
import { EnrolDialog } from './Enrol'
import { dayOf, type Paged, Retry, states, unitTree, useAddress } from './parts'
import './faces.css'

const SIZE = 50

export default function Faces() {
  const at = useAddress()
  const units = at.ids('unit')
  const state = (at.get('state') as FaceState | null) ?? 'Missing'
  const page = Number(at.get('page') ?? 0)
  const [q, setQ] = useState(at.get('q') ?? '')
  const typed = useDeferredValue(q)
  const choices = useListChoices()
  const summary = useApi<FaceSummary>('faces/summary', { unit: units })
  const { data, error, refetch, isPlaceholderData } = useApi<Paged<FacePersonRow>>('faces/people', { state, unit: units, q: typed, page })
  const [person, setPerson] = useState<number | null>(null)
  const s = summary.data
  // the address follows the typing, so that a reload shows the same list
  useEffect(() => {
    const t = setTimeout(() => (at.get('q') ?? '') !== q && at.set({ q, page: null }), 300)
    return () => clearTimeout(t)
  }, [q]) // eslint-disable-line react-hooks/exhaustive-deps

  const show = (v: FaceState) => at.set({ state: v === 'Missing' ? null : v, page: null })
  const next = () => {
    const rows = data?.rows ?? []
    const i = rows.findIndex((r) => r.id === person)
    // after saving, the person has left the list of those without a face
    setPerson((rows.slice(i + 1).find((r) => r.id !== person && r.state !== 'Enrolled') ?? rows.find((r) => r.id !== person && r.state !== 'Enrolled'))?.id ?? null)
  }
  const more = (data?.rows ?? []).some((r) => r.id !== person && r.state !== 'Enrolled')
  const pages = Math.ceil((data?.total ?? 0) / SIZE)
  return (
    <Page title="Faces" lead="A stored face lets people punch at every FaceMarQ kiosk of their unit.">
      <Panel>
        <div className="fc-progress">
          <div>
            <span className="fc-big num">{s ? count(s.enrolled) : ' '}</span>
            <span className="muted">of {s ? count(s.people) : ' '} people are enrolled</span>
          </div>
          <Meter label="People with a stored face" value={s?.enrolled ?? 0} max={s?.people || 1} tone="ok" />
        </div>
      </Panel>
      <div className="filters">
        <Search value={q} onChange={setQ} placeholder="Name or number" />
        {choices?.units.length !== 1 && (
          <div style={{ width: 240 }}>
            <Combobox aria-label="Units" multiple noun="units" allLabel="All units" options={unitTree(choices?.units)} value={units} onChange={(v) => at.set({ unit: v, page: null })} />
          </div>
        )}
      </div>
      <Tabs
        label="State of the face"
        value={state}
        onChange={show}
        tabs={(['Missing', 'OnWall', 'Enrolled', 'Withdrawn'] as const).map((k) => ({ value: k, label: states[k].label, icon: states[k].icon, count: s ? { Missing: s.missing, OnWall: s.onWall, Enrolled: s.enrolled, Withdrawn: s.withdrawn }[k] : undefined }))}
      />
      {error && !data && <Retry error={error} again={() => void refetch()} />}
      <Panel
        flush
        foot={
          pages > 1 && (
            <>
              <span className="grow num">
                {page * SIZE + 1} to {Math.min((page + 1) * SIZE, data!.total)} of {count(data!.total)}
              </span>
              <Button size="sm" icon="caret-left" disabled={page === 0} onClick={() => at.set({ page: page - 1 || null })}>
                Before
              </Button>
              <Button size="sm" iconEnd="caret-right" disabled={page + 1 >= pages} onClick={() => at.set({ page: page + 1 })}>
                Next
              </Button>
            </>
          )
        }
      >
        <Table
          caption="People and their stored faces"
          rows={data?.rows}
          loading={!data && !error}
          stale={isPlaceholderData}
          rowKey={(r) => r.id}
          empty={
            <Empty icon={state === 'Missing' ? 'seal-check' : 'scan-smiley'} title={q ? 'Nobody matches' : state === 'Missing' ? 'Everybody has a face' : state === 'Enrolled' ? 'Nobody is enrolled yet' : state === 'OnWall' ? 'Nobody is known only to wall terminals' : 'Nobody has withdrawn the permission'}>
              {state === 'Enrolled' && !q ? 'Start with the people under "No face yet".' : undefined}
            </Empty>
          }
          columns={[
            { key: 'name', head: 'Person', phone: 'title', cell: (r) => <Link className="fc-who" to={`/people/${r.id}?tab=faces`}><Person name={r.name} sub={r.empNo} src={file(r.photoId)} /></Link> },
            { key: 'unit', head: 'Unit', cell: (r) => <span className="fc-two"><span>{r.unit}</span><small>{r.department}</small></span> },
            { key: 'state', head: 'Face', cell: (r) => <Pill tone={states[r.state].tone} icon={states[r.state].icon}>{r.state === 'Enrolled' ? `${r.faces} ${r.faces === 1 ? 'picture' : 'pictures'}` : states[r.state].label}</Pill> },
            state === 'Enrolled' && { key: 'since', head: 'Since', cell: (r) => <span className="fc-two"><span>{dayOf(r.since)}</span><small>{r.source === 'Camera' ? 'With the camera' : r.source === 'Photo' ? 'From photos' : r.source}</small></span> },
            { key: 'do', head: '', label: 'Action', align: 'right', cell: (r) => <Button size="sm" kind={r.state === 'Missing' || r.state === 'OnWall' ? 'tint' : 'quiet'} icon="camera" onClick={() => setPerson(r.id)}>{r.state === 'Enrolled' ? 'Renew' : 'Store face'}</Button> },
          ]}
        />
      </Panel>
      {person != null && <EnrolDialog id={person} onClose={() => setPerson(null)} onNext={more ? next : undefined} />}
    </Page>
  )
}
