import { useState } from 'react'
import { Link, useNavigate } from 'react-router'
import type { ReportGallery, ReportInfo, ReportView } from '@/api/reports'
import { call, queries, refresh, useSend } from '@/app/api'
import { useSession } from '@/app/session'
import { Button, Dialog, Empty, Icon, IconButton, type IconName, Menu, Note, Page, Panel, Search, Skeleton, TextField, confirm } from '@/ui'
import { fieldError } from '@/app/api'
import { fits, useGallery } from './lib.ts'

export default function Gallery() {
  const g = useGallery()
  const { can } = useSession()
  const go = useNavigate()
  const [q, setQ] = useState('')
  const [rename, setRename] = useState<ReportView | null>(null)
  const typed = q.trim()
  const reports = g.data?.reports ?? []
  const found = typed ? reports.map((r) => [fits(r, typed), r] as const).filter(([n]) => n > 0).sort((a, b) => b[0] - a[0]).map(([, r]) => r) : []
  const views = (g.data?.views ?? []).filter((v) => !typed || v.name.toLowerCase().includes(typed.toLowerCase()))
  const byKey = new Map(reports.map((r) => [r.key, r]))
  const questions = [...new Set(reports.map((r) => r.question))]
  const stars = new Set(g.data?.favourites)
  const remove = useSend((id: string) => call('DELETE', `reports/views/${id}`), { areas: ['reports'], done: 'View deleted' })

  return (
    <Page
      title="Reports"
      lead="Pick a question. Every report can be filtered, grouped, printed and saved as Excel."
      actions={
        <form
          onSubmit={(e) => {
            e.preventDefault()
            if (found[0]) go(`/reports/${found[0].key}`)
          }}
        >
          <Search value={q} onChange={setQ} placeholder="Find a report" width={300} />
        </form>
      }
    >
      {g.error && !g.data ? (
        <Note tone="absent" action={<Button size="sm" onClick={() => void g.refetch()}>Try again</Button>}>
          {g.error.message}
        </Note>
      ) : !g.data ? (
        <Loading />
      ) : typed ? (
        found.length || views.length ? (
          <section className="rp-group">
            <h2>{found.length === 1 ? '1 report' : `${found.length} reports`}</h2>
            {views.length > 0 && <Shelf label="Saved views" items={views.map((v) => ({ key: v.id, to: `/reports/${v.report}?${v.query}`, icon: 'push-pin', text: v.name }))} />}
            <div className="rp-cards">
              {found.map((r) => (
                <Card key={r.key} r={r} star={stars.has(r.key)} />
              ))}
            </div>
          </section>
        ) : (
          <Panel>
            <Empty icon="magnifying-glass" title="No report with these words" action={<Button onClick={() => setQ('')}>Show all reports</Button>}>
              Try what it is about, such as late, muster or overtime.
            </Empty>
          </Panel>
        )
      ) : (
        <>
          <Panel className="rp-yours">
            <Shelf label="Favourites" empty="Press the star on a report to keep it here." items={g.data.favourites.map((k) => ({ key: k, to: `/reports/${k}`, icon: (byKey.get(k)?.icon ?? 'star') as IconName, text: byKey.get(k)?.title ?? k }))} />
            <Shelf label="Used last" empty="Reports you open appear here." items={g.data.recent.map((k) => ({ key: k, to: `/reports/${k}`, icon: 'clock-counter-clockwise', text: byKey.get(k)?.title ?? k }))} />
            <Shelf
              label="Saved views"
              empty="Choose filters in a report and save them under a name."
              items={g.data.views.map((v) => ({
                key: v.id,
                to: `/reports/${v.report}?${v.query}`,
                icon: 'push-pin',
                text: v.name,
                title: byKey.get(v.report)?.title,
                menu: (
                  <Menu
                    trigger={<IconButton size="sm" icon="dots-three" label={`More for ${v.name}`} />}
                    items={[
                      { label: 'Rename', icon: 'pencil-simple', onSelect: () => setRename(v) },
                      { label: 'Delete', icon: 'trash', danger: true, onSelect: () => void confirm({ title: `Delete the view ${v.name}?`, body: 'The report itself stays.', action: 'Delete view', danger: true }).then((ok) => ok && remove.mutate(v.id)) },
                    ]}
                  />
                ),
              }))}
            />
          </Panel>
          {questions.map((question) => (
            <section key={question} className="rp-group">
              <h2>{question}</h2>
              <div className="rp-cards">
                {reports
                  .filter((r) => r.question === question)
                  .map((r) => (
                    <Card key={r.key} r={r} star={stars.has(r.key)} />
                  ))}
                {question === 'What do we pay?' && can('payroll.export') && (
                  <Tile to="/reports/payroll" icon="currency-inr" title="Payroll export" about="Check a month and hand it over as a file in the layout your payroll needs." />
                )}
              </div>
            </section>
          ))}
        </>
      )}
      {rename && <Rename view={rename} onClose={() => setRename(null)} />}
    </Page>
  )
}

type Item = { key: string; to: string; icon: IconName; text: string; title?: string; menu?: React.ReactNode }
function Shelf({ label, items, empty }: { label: string; items: Item[]; empty?: string }) {
  return (
    <div className="rp-shelf">
      <span className="rp-shelf-name">{label}</span>
      <div className="rp-chips">
        {items.map((i) => (
          <span key={i.key} className="rp-chip" title={i.title}>
            <Link to={i.to}>
              <Icon name={i.icon} size={17} />
              {i.text}
            </Link>
            {i.menu}
          </span>
        ))}
        {!items.length && <span className="faint sm">{empty}</span>}
      </div>
    </div>
  )
}

function Tile({ to, icon, title, about, end }: { to: string; icon: IconName; title: string; about: string; end?: React.ReactNode }) {
  return (
    <div className="rp-card">
      <span className="rp-card-icon">
        <Icon name={icon} size={22} />
      </span>
      <div>
        <Link to={to} className="rp-card-title">
          {title}
        </Link>
        <p>{about}</p>
      </div>
      {end}
    </div>
  )
}

function Card({ r, star }: { r: ReportInfo; star: boolean }) {
  return <Tile to={`/reports/${r.key}`} icon={r.icon as IconName} title={r.title} about={r.about} end={<Star report={r.key} title={r.title} on={star} />} />
}

export function Star({ report, title, on }: { report: string; title: string; on: boolean }) {
  // shown at once; put back when the server refuses
  const turn = useSend((next: boolean) => call('PUT', 'reports/favourites', { report, on: next }), {
    onMutate: (next) => {
      queries.setQueriesData<ReportGallery>({ queryKey: ['reports', '/api/reports'] }, (g) => g && { ...g, favourites: next ? [...g.favourites, report] : g.favourites.filter((f) => f !== report) })
    },
    onSettled: () => void refresh('reports'),
  })
  return (
    <span className="rp-star" data-on={on || undefined}>
      <IconButton size="sm" icon="star" fill={on} label={on ? `Remove ${title} from your favourites` : `Keep ${title} in your favourites`} aria-pressed={on} onClick={() => turn.mutate(!on)} />
    </span>
  )
}

function Rename({ view, onClose }: { view: ReportView; onClose: () => void }) {
  const [name, setName] = useState(view.name)
  const save = useSend(() => call('PUT', `reports/views/${view.id}`, { name }), { areas: ['reports'], done: 'View renamed', after: onClose })
  return (
    <Dialog
      open
      onClose={onClose}
      title="Rename view"
      onSubmit={() => save.mutate()}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button kind="primary" submit busy={save.isPending}>
            Rename
          </Button>
        </>
      }
    >
      <TextField label="Name" value={name} onChange={setName} error={fieldError(save.error, 'name')} autoFocus />
    </Dialog>
  )
}

const Loading = () => (
  <>
    <Panel>
      <Skeleton h={110} />
    </Panel>
    <div className="rp-cards">
      {Array.from({ length: 6 }, (_, i) => (
        <div key={i} className="rp-card">
          <Skeleton h={62} />
        </div>
      ))}
    </div>
  </>
)
