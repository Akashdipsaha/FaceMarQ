import { useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import type { ReportInfo, ReportScheduleInput, ReportScheduleList, ReportScheduleRow, ReportSending, ScheduleRhythm } from '@/api/reports'
import { call, fieldError, useApi, useSend } from '@/app/api'
import { useSession } from '@/app/session'
import { showDay } from '@/lib/dates'
import { Button, Drawer, Empty, IconButton, Menu, NumberField, Note, Page, Panel, Pill, Segmented, SelectField, Skeleton, Switch, Table, TextArea, TextField, TimeField, confirm } from '@/ui'
import { change, clock, PERIODS, periodLabel, useGallery } from './lib.ts'
import { clean } from './Report.tsx'

const WEEKDAYS = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday']
const nth = (n: number) => `${n}${n % 10 === 1 && n !== 11 ? 'st' : n % 10 === 2 && n !== 12 ? 'nd' : n % 10 === 3 && n !== 13 ? 'rd' : 'th'}`
const rhythm = (r: { rhythm: ScheduleRhythm; day: number | null; sendAt: number | null }) =>
  `${r.rhythm === 'Daily' ? 'Every day' : r.rhythm === 'Weekly' ? `Every ${WEEKDAYS[(r.day ?? 1) - 1]}` : r.day === 31 ? 'On the last day of the month' : `On the ${nth(r.day ?? 1)} of the month`}, ${clock(r.sendAt ?? 0)}`
const local = (at: string) => `${showDay(at.slice(0, 10), 'normal')}, ${at.slice(11, 16)}`
const moment = new Intl.DateTimeFormat('en-IN', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit', hour12: false, timeZone: 'Asia/Kolkata' })

type Draft = { id: number | null; name: string; report: string; query: string; rhythm: ScheduleRhythm; day: number; sendAt: number | null; recipients: string; format: string; enabled: boolean }

export default function Schedules() {
  const list = useApi<ReportScheduleList>('reports/schedules', {}, { every: 30_000 })
  const reports = useGallery().data?.reports
  const { isAdmin, can } = useSession()
  const [params, setParams] = useSearchParams()
  const wanted = reports?.find((r) => r.key === params.get('new'))
  const [edit, setEdit] = useState<Draft | null>(null)
  const [history, setHistory] = useState<ReportScheduleRow | null>(null)
  const rows = list.data?.rows
  const draft = edit ?? (wanted ? fresh(wanted, params.get('q') ?? '') : null)
  const close = () => {
    setEdit(null)
    if (params.has('new')) setParams({}, { replace: true })
  }
  const send = useSend((r: ReportScheduleRow) => call('POST', `reports/schedules/${r.id}/send`), { areas: ['reports'], done: (_, r) => `${r.name} was sent` })
  const turn = useSend((r: ReportScheduleRow) => call('PUT', `reports/schedules/${r.id}`, { ...inputOf(r), enabled: !r.enabled }), { areas: ['reports'], done: (_, r) => `${r.name} is ${r.enabled ? 'paused' : 'on again'}` })
  const remove = useSend((r: ReportScheduleRow) => call('DELETE', `reports/schedules/${r.id}`), { areas: ['reports'], done: 'Deleted' })

  return (
    <Page
      title="Sent regularly"
      lead="Reports that arrive by e-mail on their own. Each shows what its owner may see."
      back={{ to: '/reports', label: 'Reports' }}
      actions={
        <Button kind="primary" icon="plus" disabled={!reports} onClick={() => setEdit(fresh(reports![0]!, ''))}>
          New
        </Button>
      }
    >
      {list.data && !list.data.mailReady && (
        <Note tone="late" action={can('setup.system') ? <Button size="sm" to="/setup/settings">Open settings</Button> : undefined}>
          No mail server is set up yet, so nothing can be sent. {can('setup.system') ? 'Add one under Setup, Settings, E-mail.' : 'Ask your administrator to add one.'}
        </Note>
      )}
      {list.error && !rows ? (
        <Note tone="absent" action={<Button size="sm" onClick={() => void list.refetch()}>Try again</Button>}>
          {list.error.message}
        </Note>
      ) : (
        <Panel flush>
          <Table
            rows={rows}
            loading={!rows}
            rowKey={(r) => r.id}
            onRow={(r) => setEdit(draftOf(r))}
            caption="Reports sent regularly"
            empty={
              <Empty icon="paper-plane-tilt" title="Nothing is sent yet" action={<Button icon="plus" disabled={!reports} onClick={() => setEdit(fresh(reports![0]!, ''))}>Send a report regularly</Button>}>
                For example yesterday's attendance to the unit heads, every morning at eight.
              </Empty>
            }
            columns={[
              { key: 'name', head: 'Name', phone: 'title', sortBy: (r) => r.name, cell: (r) => <span className="rp-two"><b>{r.name}</b><small>{r.reportTitle}, {r.covers.toLowerCase()}</small></span> },
              { key: 'when', head: 'When', cell: (r) => rhythm(r) },
              { key: 'to', head: 'To', cell: (r) => <span className="rp-two"><span className="truncate" title={r.recipients.join(', ')}>{r.recipients[0]}</span>{r.recipients.length > 1 && <small>and {r.recipients.length - 1} more</small>}</span> },
              isAdmin && { key: 'owner', head: 'Owner', cell: (r) => r.owner },
              { key: 'next', head: 'Next', sortBy: (r) => r.next, cell: (r) => (r.next ? <span className="num nowrap">{local(r.next)}</span> : <span className="faint">Paused</span>) },
              { key: 'last', head: 'Last time', cell: (r) => <Last r={r} /> },
              {
                key: 'more',
                head: '',
                label: 'More',
                width: 56,
                phone: 'end',
                cell: (r) => (
                  <span onClick={(e) => e.stopPropagation()}>
                    <Menu
                      trigger={<IconButton icon="dots-three" label={`More for ${r.name}`} busy={send.isPending && send.variables?.id === r.id} />}
                      items={[
                        { label: 'Send now', icon: 'paper-plane-tilt', disabled: !list.data?.mailReady, onSelect: () => void confirm({ title: `Send ${r.name} now?`, body: `It goes to ${r.recipients.length === 1 ? r.recipients[0] : `${r.recipients.length} addresses`} at once. The regular time stays.`, action: 'Send now' }).then((ok) => ok && send.mutate(r)) },
                        { label: 'Change', icon: 'pencil-simple', onSelect: () => setEdit(draftOf(r)) },
                        { label: r.enabled ? 'Pause' : 'Switch on', icon: r.enabled ? 'pause' : 'play', onSelect: () => turn.mutate(r) },
                        { label: 'What was sent', icon: 'clock-counter-clockwise', onSelect: () => setHistory(r) },
                        { separator: true },
                        { label: 'Delete', icon: 'trash', danger: true, onSelect: () => void confirm({ title: `Delete ${r.name}?`, body: 'It is no longer sent. The report itself stays.', action: 'Delete', danger: true }).then((ok) => ok && remove.mutate(r)) },
                      ]}
                    />
                  </span>
                ),
              },
            ]}
          />
        </Panel>
      )}
      {draft && reports && <Form key={`${draft.id}-${draft.report}`} start={draft} reports={reports} onClose={close} />}
      {history && <History of={history} onClose={() => setHistory(null)} />}
    </Page>
  )
}

function Last({ r }: { r: ReportScheduleRow }) {
  if (r.problem)
    return (
      <span className="rp-two" title={r.problem}>
        <Pill tone="absent" icon="warning-circle">
          {r.lastSent && r.retryAt == null ? 'Unclear' : 'Not sent'}
        </Pill>
        <small className="rp-problem">{r.problem}{r.retryAt ? ` Next try at ${r.retryAt.slice(11, 16)}.` : ''}</small>
      </span>
    )
  return r.lastSent ? <span className="num nowrap">{moment.format(new Date(r.lastSent))}</span> : <span className="faint">Not sent yet</span>
}

const inputOf = (r: ReportScheduleRow): ReportScheduleInput => ({ name: r.name, report: r.report, query: r.query, rhythm: r.rhythm, day: r.day, sendAt: r.sendAt, recipients: r.recipients, format: r.format, enabled: r.enabled })
const draftOf = (r: ReportScheduleRow): Draft => ({ ...inputOf(r), id: r.id, name: r.name, query: r.query, day: r.day ?? 1, sendAt: r.sendAt, recipients: r.recipients.join('\n') })
/** Dates that stand still make no sense here, so a new schedule takes a period that moves with the calendar. */
function fresh(r: ReportInfo, query: string): Draft {
  const q = new URLSearchParams(clean(new URLSearchParams(query)))
  const was = q.get('period') ?? r.period
  return { id: null, name: r.title, report: r.key, query: change(q, { from: null, to: null, period: r.period ? (was === 'today' || q.has('from') ? 'yesterday' : was) : null }).toString(), rhythm: was === 'thisMonth' || was === 'lastMonth' ? 'Monthly' : was === 'lastWeek' ? 'Weekly' : 'Daily', day: 1, sendAt: 480, recipients: '', format: 'xlsx', enabled: true }
}

function Form({ start, reports, onClose }: { start: Draft; reports: ReportInfo[]; onClose: () => void }) {
  const [d, setD] = useState(start)
  const set = (c: Partial<Draft>) => setD((x) => ({ ...x, ...c }))
  const info = reports.find((r) => r.key === d.report)
  const q = new URLSearchParams(d.query)
  const filters = [...new Set([...q.keys()])].filter((k) => k !== 'period').length
  const save = useSend(
    () => {
      const input: ReportScheduleInput = { ...d, day: d.rhythm === 'Daily' ? null : d.day, recipients: d.recipients.split(/[\s,;]+/).filter(Boolean) }
      return d.id ? call('PUT', `reports/schedules/${d.id}`, input) : call('POST', 'reports/schedules', input)
    },
    { areas: ['reports'], done: d.id ? 'Saved' : 'It will be sent from now on', after: onClose },
  )
  const error = (f: string) => fieldError(save.error, f)
  return (
    <Drawer
      open
      onClose={onClose}
      dirty={JSON.stringify(d) !== JSON.stringify(start)}
      title={d.id ? 'Change what is sent' : 'Send a report regularly'}
      onSubmit={() => save.mutate()}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button kind="primary" submit busy={save.isPending}>
            {d.id ? 'Save' : 'Start sending'}
          </Button>
        </>
      }
    >
      <div className="stack rp-form">
        <SelectField
          label="Report"
          value={d.report}
          error={error('report')}
          options={reports.map((r) => ({ value: r.key, label: r.title }))}
          onChange={(k) => {
            const r = reports.find((x) => x.key === k)!
            const next = fresh(r, '')
            set({ report: k, query: next.query, name: d.name === info?.title ? r.title : d.name })
          }}
        />
        {info?.period && <SelectField label="Period" hint="Counted from the day it is sent." value={q.get('period') ?? info.period} error={error('period')} options={PERIODS.filter((p) => p.key !== 'today' || d.query.includes('today')).map((p) => ({ value: p.key, label: p.label }))} onChange={(p) => set({ query: change(q, { period: p }).toString() })} />}
        <p className="sm muted">
          {filters ? 'Filters and columns are taken from the report as you left it. ' : 'Everything you may see, with the usual columns. '}
          <Link className="link" to={`/reports/${d.report}?${d.query}`}>
            Open the report
          </Link>{' '}
          to choose others, then press Send regularly.
        </p>
        <TextField label="Name" hint="The subject of the e-mail." value={d.name} onChange={(name) => set({ name })} error={error('name')} />
        <div className="stack" style={{ gap: 8 }}>
          <Segmented label="How often" value={d.rhythm} onChange={(r) => set({ rhythm: r, day: 1 })} options={[{ value: 'Daily', label: 'Every day' }, { value: 'Weekly', label: 'Every week' }, { value: 'Monthly', label: 'Every month' }]} />
          <div className="rp-when">
            {d.rhythm === 'Weekly' && <SelectField label="On" value={d.day} error={error('day')} onChange={(day) => set({ day })} options={WEEKDAYS.map((w, i) => ({ value: i + 1, label: w }))} />}
            {d.rhythm === 'Monthly' && <NumberField label="On day" hint={d.day > 28 ? 'Or the last day of a shorter month.' : undefined} min={1} max={31} value={d.day} error={error('day')} onChange={(day) => set({ day: day ?? 1 })} />}
            <TimeField label="At" value={d.sendAt} onChange={(sendAt) => set({ sendAt })} error={error('sendAt')} />
          </div>
        </div>
        <TextArea label="To" hint="One e-mail address per line. They all see each other." rows={3} value={d.recipients} onChange={(recipients) => set({ recipients })} error={error('recipients')} />
        <Segmented label="File" value={d.format} onChange={(format) => set({ format })} options={[{ value: 'xlsx', label: 'Excel', icon: 'file-xls' }, { value: 'csv', label: 'CSV', icon: 'file-csv' }]} />
        <Switch checked={d.enabled} onChange={(enabled) => set({ enabled })} label="Send" hint={d.enabled ? `${rhythm({ ...d, day: d.day })}${periodLabel(q.get('period')) ? `, with the figures of ${periodLabel(q.get('period'))!.toLowerCase()}` : ''}` : 'Paused until you switch it on.'} />
      </div>
    </Drawer>
  )
}

const TOLD: Record<string, string> = { Added: 'Set up', Changed: 'Changed', Sent: 'Sent', 'Could not send': 'Could not be sent', 'Sending unclear': 'May not have arrived' }
function History({ of, onClose }: { of: ReportScheduleRow; onClose: () => void }) {
  const list = useApi<ReportSending[]>(`reports/schedules/${of.id}/history`)
  return (
    <Drawer open onClose={onClose} title={of.name} sub="What was sent, and what was changed">
      {list.error ? (
        <Note tone="absent">{list.error.message}</Note>
      ) : !list.data ? (
        <Skeleton h={160} />
      ) : (
        <ul className="rp-history">
          {list.data.map((h, i) => (
            <li key={i}>
              <span className="num faint nowrap">{moment.format(new Date(h.at))}</span>
              <span className="rp-two">
                <b>{TOLD[h.action] ?? h.action}</b>
                <small>{[h.detail, h.by].filter(Boolean).join(', ')}</small>
              </span>
            </li>
          ))}
        </ul>
      )}
    </Drawer>
  )
}
