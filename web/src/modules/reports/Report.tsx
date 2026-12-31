import { useMemo, useState } from 'react'
import { useNavigate, useParams } from 'react-router'
import type { ReportInfo, ReportPage, ReportPerson } from '@/api/reports'
import { call, fieldError, useApi, useChoices, useSend } from '@/app/api'
import { useFocus } from '@/app/focus-store'
import { useSession } from '@/app/session'
import { monthOf, showDay, showRange, today } from '@/lib/dates'
import { Button, Checkbox, Columns, Combobox, DefList, Dialog, Empty, type IconName, Menu, Note, NumberField, Page, Panel, Popover, RangeField, SelectField, Skeleton, Stat, Switch, TextField, type Tone, count, toast } from '@/ui'
import { Star } from './Gallery.tsx'
import { hours, nameOf, periodLabel, periodOf, TONE_COLORS, toneOf, useAddress, useDownload, useGallery, useUnits } from './lib.ts'
import { ReportPaper } from './Paper.tsx'
import { PART, Sheet } from './Sheet.tsx'

const MOST_ON_PAPER = 5000

export default function Report() {
  const { key = '' } = useParams()
  const g = useGallery()
  const info = g.data?.reports.find((r) => r.key === key)
  if (g.error && !g.data)
    return (
      <Page title="Report" back={{ to: '/reports', label: 'Reports' }}>
        <Note tone="absent" action={<Button size="sm" onClick={() => void g.refetch()}>Try again</Button>}>
          {g.error.message}
        </Note>
      </Page>
    )
  if (g.data && !info)
    return (
      <Page title="Report" back={{ to: '/reports', label: 'Reports' }}>
        <Panel>
          <Empty icon="magnifying-glass" title="There is no such report" action={<Button to="/reports">All reports</Button>}>
            The address may be old.
          </Empty>
        </Panel>
      </Page>
    )
  // another report starts afresh
  return info ? <One key={key} info={info} star={g.data!.favourites.includes(key)} company={g.data!.company} /> : <Page title="Report"><Skeleton h={420} r={18} /></Page>
}

/** Words of the address that belong to a report. Everything else is left out of what is sent and saved. */
const KNOWN = ['period', 'from', 'to', 'unit', 'department', 'designation', 'grade', 'batch', 'category', 'shift', 'person', 'show', 'per', 'symbols', 'line', 'group', 'col', 'only', 'least', 'sort']
export const clean = (q: URLSearchParams) => {
  const out = new URLSearchParams()
  for (const [k, v] of q) if (KNOWN.includes(k)) out.append(k, v)
  return out.toString()
}

function One({ info, star, company }: { info: ReportInfo; star: boolean; company: string }) {
  const focus = useFocus()
  const a = useAddress()
  const { can, displayName } = useSession()
  const go = useNavigate()
  const query = clean(a.params)
  const address = `/api/reports/run/${info.key}${query ? `?${query}` : ''}`
  const page = useApi<ReportPage>(`reports/run/${info.key}`, { ...pack(query), take: PART })
  const file = useDownload()
  const [paper, setPaper] = useState<{ page: ReportPage; split: boolean } | null>(null)
  const [printing, setPrinting] = useState(false)
  const [saving, setSaving] = useState(false)
  const data = page.data
  const sorted = a.get('sort')
  const sort = sorted ? { key: sorted.replace(/^-/, ''), desc: sorted.startsWith('-') } : null
  const period = !info.period ? `As of ${showDay(today(), 'normal')}` : data?.from && data.to ? showRange(data.from, data.to) : ''

  const print = async (split: boolean) => {
    if (data && data.total > MOST_ON_PAPER) return toast.error(`${count(data.total)} lines are too many for paper. Choose fewer units or a shorter period, or use Excel.`)
    setPrinting(true)
    try {
      setPaper({ page: await call<ReportPage>('GET', `${address}${query ? '&' : '?'}take=${MOST_ON_PAPER}`), split })
    } catch (e) {
      toast.error((e as Error).message)
    } finally {
      setPrinting(false)
    }
  }
  const save = (format: string) => void file.get(`/api/reports/run/${info.key}/file?format=${format}${query ? `&${query}` : ''}`)
  // what is kept for later must not depend on what is chosen at the top by then
  const kept = focus && !new URLSearchParams(query).has('unit') ? `${query ? `${query}&` : ''}unit=${focus}` : query
  const linkTo = can('time.view') ? (id: number, date: string | null) => `/time/person/${id}?month=${monthOf(date ?? data?.to ?? today())}` : can('people.view') ? (id: number) => `/people/${id}` : undefined

  return (
    <Page
      wide
      title={info.title}
      lead={info.about}
      back={{ to: '/reports', label: 'Reports' }}
      actions={
        <>
          <Star report={info.key} title={info.title} on={star} />
          {can('reports.schedule') && (
            <Button icon="paper-plane-tilt" to={`/reports/schedules?new=${info.key}&q=${encodeURIComponent(kept)}`}>
              Send regularly
            </Button>
          )}
          <Button icon="printer" busy={printing} disabled={!data?.total} onClick={() => void print(false)}>
            Print
          </Button>
          <Button kind="primary" icon="file-xls" busy={file.busy} disabled={!data} onClick={() => save('xlsx')}>
            Excel
          </Button>
          <Menu
            trigger={<Button icon="dots-three" aria-label="More">More</Button>}
            items={[
              { label: 'Save as a view', icon: 'push-pin', onSelect: () => setSaving(true) },
              { label: 'CSV file', icon: 'file-csv', onSelect: () => save('csv') },
              { label: 'Print, each group on its own page', icon: 'printer', hidden: (data?.groups.length ?? 0) < 2, onSelect: () => void print(true) },
              { separator: true },
              { label: 'Clear all choices', icon: 'eraser', disabled: !query, onSelect: () => go(`/reports/${info.key}`, { replace: true }) },
            ]}
          />
        </>
      }
    >
      <Options info={info} />
      {page.error ? (
        <Note tone="absent" action={<Button size="sm" onClick={() => void page.refetch()}>Try again</Button>}>
          {page.error.message}
        </Note>
      ) : !data ? (
        <Skeleton h={520} r={18} />
      ) : (
        <>
          <Figures page={data} />
          {data.warning && <Note tone="late">{data.warning}</Note>}
          {data.total === 0 ? (
            <Panel>
              <Empty icon={info.icon as IconName} title="Nothing to list" action={query ? <Button onClick={() => go(`/reports/${info.key}`, { replace: true })}>Clear all choices</Button> : undefined}>
                {info.period ? `No line fits these choices for ${period}.` : 'No line fits these choices.'}
              </Empty>
            </Panel>
          ) : (
            <div>
              <Sheet
                label={info.title}
                first={data}
                address={address}
                sort={sort}
                stale={page.isPlaceholderData}
                linkTo={linkTo}
                onSort={(k) => a.set({ sort: sort?.key !== k ? k : sort.desc ? null : `-${k}` })}
              />
            </div>
          )}
          <Panel title="How this is counted">
            <div className="rp-notes">
              <DefList rows={info.notes.map((n) => [n.term, n.text])} />
              {data.legend.length > 0 && (
                <ul className="rp-legend">
                  {data.legend.map((l) => (
                    <li key={l.symbol}>
                      <span className="rp-symbol" data-tone={toneOf(l.symbol)}>
                        {l.symbol}
                      </span>
                      {l.name}
                    </li>
                  ))}
                </ul>
              )}
            </div>
          </Panel>
        </>
      )}
      {saving && <SaveView report={info.key} query={kept} onClose={() => setSaving(false)} />}
      {paper && <ReportPaper company={company} title={info.title} period={period} page={paper.page} split={paper.split} madeBy={displayName} onDone={() => setPaper(null)} />}
    </Page>
  )
}

/** The address as parameters, lists kept as lists. */
const pack = (query: string) => {
  const out: Record<string, string[]> = {}
  for (const [k, v] of new URLSearchParams(query)) (out[k] ??= []).push(v)
  return out
}

function Figures({ page }: { page: ReportPage }) {
  const c = page.chart
  const format = (n: number) => (c?.hours ? hours(n) : count(n))
  return (
    <Panel className="rp-top">
      <div className="rp-figures">
        {page.figures.map((f) => (
          <Stat key={f.label} label={f.label} value={f.value} tone={f.tone && f.tone !== 'brand' ? (f.tone as Tone) : undefined} detail={f.detail ?? undefined} format={f.type === 'Hours' ? hours : undefined} />
        ))}
      </div>
      {c && (
        <div className="rp-chart no-print">
          <Columns label={c.label} height={180} stacked={c.stacked} format={format} data={c.points} series={c.series.map((s) => ({ name: s.name, color: TONE_COLORS[s.tone] ?? 'var(--series-1)' }))} />
        </div>
      )}
    </Panel>
  )
}

/* ------------------------------------------------------------------ choices */

const LISTS = [
  { key: 'designation', from: 'designations', label: 'Designation', all: 'All designations' },
  { key: 'category', from: 'categories', label: 'Category', all: 'All categories' },
  { key: 'grade', from: 'grades', label: 'Grade', all: 'All grades' },
  { key: 'batch', from: 'batches', label: 'Batch', all: 'All batches' },
] as const

function Options({ info }: { info: ReportInfo }) {
  const a = useAddress()
  const lists = useChoices()
  const units = useUnits()
  const range = useMemo(() => periodOf(a.params, info.period), [a.params, info.period])
  const show = a.get('show') ?? info.show[0]?.value ?? ''
  const people = info.key !== 'terminals'
  const named = (list: { id: number; name: string }[] | undefined) => (list ?? []).map((o) => ({ value: o.id, label: o.name }))
  const hidden = LISTS.reduce((n, l) => n + (a.ids(l.key).length ? 1 : 0), 0) + (a.ids('shift').length ? 1 : 0) + (a.ids('person').length ? 1 : 0) + (a.get('least') ? 1 : 0)
  const group = a.get('group') ?? info.group ?? 'none'
  return (
    <div className="rp-options no-print">
      {info.period && (
        <div className="rp-period">
          <RangeField
            size="sm"
            value={range}
            maxDays={info.maxDays}
            max={info.future ? '2100-12-31' : undefined}
            onChange={(r) => {
              const name = nameOf(r, info.period)
              a.set(name ? { period: name === info.period ? null : name, from: null, to: null } : { period: null, from: r.from, to: r.to })
            }}
          />
        </div>
      )}
      {(!lists || units.length > 1) && <Combobox multiple size="sm" aria-label="Units" allLabel="All units" noun="units" options={units} value={a.ids('unit')} onChange={(v) => a.set({ unit: v })} />}
      {people && <Combobox multiple size="sm" aria-label="Departments" allLabel="All departments" noun="departments" options={named(lists?.departments)} value={a.ids('department')} onChange={(v) => a.set({ department: v })} />}
      {info.show.length > 0 && <SelectField size="sm" aria-label="What to list" value={show} onChange={(v) => a.set({ show: v === info.show[0]!.value ? null : v })} options={info.show} />}
      {info.per.length > 0 && <SelectField size="sm" aria-label="One line for each" value={a.get('per') ?? info.per[0]!.value} onChange={(v) => a.set({ per: v === info.per[0]!.value ? null : v, sort: null })} options={info.per.map((p) => ({ value: p.value, label: `One line per ${p.label.toLowerCase()}` }))} />}
      {info.lines.length > 0 && <Inside info={info} />}
      {info.groups.length > 0 && (
        <SelectField size="sm" aria-label="Group by" icon="rows" value={group} onChange={(v) => a.set({ group: v === (info.group ?? 'none') ? null : v })} options={[{ value: 'none', label: 'Not grouped' }, ...info.groups.map((o) => ({ value: o.value, label: `By ${o.label.toLowerCase()}` }))]} />
      )}
      {(people || info.least) && (
        <Popover
          trigger={
            <Button size="sm" icon="funnel" kind={hidden ? 'tint' : 'secondary'}>
              {hidden ? `More filters, ${hidden}` : 'More filters'}
            </Button>
          }
        >
          <div className="rp-more">
            {info.least && <NumberField label={`${info.least.label}, ${info.least.unit}`} value={Number(a.get('least') ?? info.least.default)} min={0} onChange={(v) => a.set({ least: v == null || v === info.least!.default ? null : v })} />}
            {people && <PickPeople />}
            {info.hasShift && <Combobox multiple label="Shift" allLabel="All shifts" noun="shifts" options={(lists?.shifts ?? []).map((s) => ({ value: s.id, label: s.code, hint: s.name }))} value={a.ids('shift')} onChange={(v) => a.set({ shift: v })} />}
            {people && LISTS.filter((l) => lists?.[l.from].length).map((l) => <Combobox key={l.key} multiple label={l.label} allLabel={l.all} noun={l.from} options={named(lists?.[l.from])} value={a.ids(l.key)} onChange={(v) => a.set({ [l.key]: v })} />)}
          </div>
        </Popover>
      )}
      <PickColumns info={info} />
      {info.only && <Switch checked={a.get('only') === '1'} onChange={(on) => a.set({ only: on ? '1' : null })} label={info.only} />}
    </div>
  )
}

/** What stands in the cell of a day in the register. */
function Inside({ info }: { info: ReportInfo }) {
  const a = useAddress()
  const chosen = a.all('line').filter((l) => info.lines.some((o) => o.value === l))
  const lines = chosen.length ? chosen : [info.lines[0]!.value]
  const symbols = a.get('symbols') ?? info.symbols[0]!.value
  return (
    <Popover
      trigger={
        <Button size="sm" icon="grid-four">
          {lines.length === 1 ? info.lines.find((l) => l.value === lines[0])!.label : `${lines.length} things per day`}
        </Button>
      }
    >
      <div className="rp-more">
        <fieldset className="rp-checks">
          <legend>In the cell of each day</legend>
          {info.lines.map((l) => (
            <Checkbox
              key={l.value}
              checked={lines.includes(l.value)}
              disabled={lines.length === 1 && lines[0] === l.value}
              onChange={(on) => {
                const next = info.lines.map((o) => o.value).filter((v) => (v === l.value ? on : lines.includes(v)))
                a.set({ line: next.length === 1 && next[0] === info.lines[0]!.value ? null : next })
              }}
            >
              {l.label}
            </Checkbox>
          ))}
        </fieldset>
        <SelectField label="Letters" value={symbols} onChange={(v) => a.set({ symbols: v === info.symbols[0]!.value ? null : v })} options={info.symbols} />
      </div>
    </Popover>
  )
}

function PickColumns({ info }: { info: ReportInfo }) {
  const a = useAddress()
  const usual = info.columns.filter((c) => c.on).map((c) => c.key)
  const chosen = a.all('col').filter((k) => info.columns.some((c) => c.key === k))
  const now = chosen.length ? chosen : usual
  const set = (next: string[]) => a.set({ col: next.length === usual.length && usual.every((k) => next.includes(k)) ? null : next })
  return (
    <Popover
      trigger={
        <Button size="sm" icon="columns" kind={chosen.length ? 'tint' : 'secondary'}>
          Columns
        </Button>
      }
    >
      <div className="rp-more">
        <fieldset className="rp-checks rp-checks-wide">
          <legend>Columns to show</legend>
          {info.columns.map((c) => (
            <span key={c.key} title={c.help ?? undefined}>
              <Checkbox checked={now.includes(c.key)} disabled={now.length === 1 && now[0] === c.key} onChange={(on) => set(info.columns.map((x) => x.key).filter((k) => (k === c.key ? on : now.includes(k))))}>
                {c.head}
              </Checkbox>
            </span>
          ))}
        </fieldset>
        <Button size="sm" kind="quiet" disabled={!chosen.length} onClick={() => a.set({ col: null })}>
          Back to the usual columns
        </Button>
      </div>
    </Popover>
  )
}

function PickPeople() {
  const a = useAddress()
  const [q, setQ] = useState('')
  const ids = a.ids('person')
  const list = useApi<ReportPerson[]>('reports/people', { q, id: ids })
  return (
    <Combobox
      multiple
      label="Single people"
      allLabel="Everybody"
      noun="people"
      placeholder="Everybody"
      onSearch={setQ}
      loading={list.isFetching}
      options={(list.data ?? []).map((p) => ({ value: p.id, label: p.name, hint: `${p.empNo}, ${p.unit}` }))}
      value={ids}
      onChange={(v) => a.set({ person: v })}
    />
  )
}

function SaveView({ report, query, onClose }: { report: string; query: string; onClose: () => void }) {
  const [name, setName] = useState('')
  const q = new URLSearchParams(query)
  const save = useSend(() => call('POST', 'reports/views', { name, report, query }), { areas: ['reports'], done: 'View saved. You find it on the Reports page.', after: onClose })
  return (
    <Dialog
      open
      onClose={onClose}
      title="Save as a view"
      sub="Keeps the period, filters, groups and columns under a name. Only you see it."
      onSubmit={() => save.mutate()}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button kind="primary" submit busy={save.isPending}>
            Save view
          </Button>
        </>
      }
    >
      <div className="stack">
        <TextField label="Name" value={name} onChange={setName} error={fieldError(save.error, 'name')} autoFocus placeholder="Late in North Mill, last week" />
        {q.has('from') ? (
          <Note>
            This view always shows {showRange(q.get('from')!, q.get('to') ?? q.get('from')!)}. For a period that moves on, choose one with a name, such as last month.
          </Note>
        ) : (
          q.has('period') && <p className="sm muted">The period stays {periodLabel(q.get('period'))?.toLowerCase()}, whenever you open it.</p>
        )}
      </div>
    </Dialog>
  )
}

