import type { JobKind, TerminalJobsPage, TerminalList } from '@/api/terminals'
import { useApi } from '@/app/api'
import { addDays, today } from '@/lib/dates'
import { Button, Combobox, Page, RangeField, Search, Segmented } from '@/ui'
import { JobTable } from './JobTable'
import { LinkOff, useAddress, useFresh, useSlow } from './parts'
import { kinds } from './words'

type Show = 'all' | 'open' | 'Failed' | 'Done' | 'Cancelled'

export default function Jobs() {
  const at = useAddress()
  useFresh()
  const list = useApi<TerminalList>('terminals')
  const [q, setQ] = useSlow(at.text('q'), (v) => at.set({ q: v }))
  const show = (at.text('state') || 'all') as Show
  const [terminal, kind, from, to] = [at.number('terminal'), at.text('kind'), at.text('from'), at.text('to')]
  const jobs = useApi<TerminalJobsPage>('terminals/jobs', { terminal, kind, from, to, q: at.text('q'), state: show === 'all' ? null : show, page: at.page || null }, { every: 30_000 })
  const range = from && to ? { from, to } : null
  const filtered = !!(terminal || kind || from || at.text('q'))
  return (
    <Page title="Jobs" lead="Everything FaceMarQ asked of the terminals, and what came of it. A job waits until its terminal calls in.">
      <LinkOff link={list.data?.link} />
      <div className="filters tm-filters">
        <Search value={q} onChange={setQ} placeholder="Name or employee number" />
        <Combobox aria-label="Terminal" size="sm" clearable placeholder="All terminals" options={(list.data?.terminals ?? []).filter((t) => t.family !== 'Kiosk').map((t) => ({ value: t.id, label: t.name, hint: t.unit }))} value={terminal} onChange={(v) => at.set({ terminal: v })} />
        <Combobox<JobKind> aria-label="Kind of job" size="sm" clearable placeholder="All kinds" options={(Object.keys(kinds) as JobKind[]).map((k) => ({ value: k, label: kinds[k].label }))} value={(kind || null) as JobKind | null} onChange={(v) => at.set({ kind: v })} />
        {range ? (
          <span className="row">
            <RangeField size="sm" value={range} onChange={(r) => at.set({ from: r.from, to: r.to })} />
            <Button kind="quiet" size="sm" onClick={() => at.set({ from: null, to: null })}>
              Any day
            </Button>
          </span>
        ) : (
          <Button size="sm" icon="calendar-blank" onClick={() => at.set({ from: addDays(today(), -6), to: today() })}>
            Any day
          </Button>
        )}
        <span className="spacer" />
        {filtered && (
          <Button kind="quiet" size="sm" onClick={() => at.set({ q: null, terminal: null, kind: null, from: null, to: null })}>
            Clear
          </Button>
        )}
      </div>
      <JobTable
        bar={
          <div className="tm-seg">
            <Segmented<Show>
              label="State"
              value={show}
              onChange={(v) => at.set({ state: v === 'all' ? null : v })}
              options={[
                { value: 'all', label: 'All' },
                { value: 'open', label: 'Open', count: jobs.data?.open },
                { value: 'Failed', label: 'Failed', count: jobs.data?.failed },
                { value: 'Done', label: 'Done' },
                { value: 'Cancelled', label: 'Cancelled' },
              ]}
            />
          </div>
        }
        data={jobs.data} stale={jobs.isPlaceholderData} error={jobs.error} again={() => void jobs.refetch()} page={at.page} onPage={(page) => at.set({ page })} 
        empty={show === 'open' ? 'Nothing is waiting' : show === 'Failed' ? 'No job failed' : filtered ? 'No job matches' : 'No jobs yet'} />
    </Page>
  )
}
