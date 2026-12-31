import { type ReactNode, useEffect, useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import type { Changed, TerminalJobRow, TerminalJobsPage } from '@/api/terminals'
import { type ApiError, call, file, useSend } from '@/app/api'
import { useSession } from '@/app/session'
import { showDay } from '@/lib/dates'
import { BulkBar, Button, Empty, Icon, Panel, Person, Pill, Table, confirm } from '@/ui'
import { Newer, Pager, Retry, useHeld } from './parts'
import { finished, jobStates, kinds, moment, plural } from './words'

const isOpen = (j: TerminalJobRow) => j.state === 'Waiting' || j.state === 'Sent'
const canRetry = (j: TerminalJobRow) => j.state === 'Failed' || j.state === 'Cancelled'

/** Jobs with what came of them. The same for one terminal and for all. */
export function JobTable({ data, stale, error, again, page, onPage, one, empty, bar }: { data: TerminalJobsPage | undefined; stale?: boolean; error?: ApiError | null; again: () => void; page: number; onPage: (p: number) => void; one?: boolean; empty: string; bar: ReactNode }) {
  const { can } = useSession()
  const [picked, setPicked] = useState<Set<string | number>>(new Set())
  useEffect(() => setPicked(new Set()), [page, empty])
  // the filters in the address say what is shown; open jobs come in the order of the terminal, new ones at the end
  const [params] = useSearchParams()
  const held = useHeld(params.get('state') === 'open' || page > 0 ? undefined : data?.rows, params.toString(), !stale)
  const shown = held.rows ?? data?.rows
  const rows = shown ?? []
  const chosen = rows.filter((j) => picked.has(j.id))
  const [toRetry, toCancel] = [chosen.filter(canRetry), chosen.filter(isOpen)]
  const clear = () => setPicked(new Set())
  const retry = useSend((jobs: number[]) => call<Changed>('POST', 'terminals/jobs/retry', { jobs }), { areas: ['terminals'], done: (r) => `${plural(r.count, 'job')} will be tried again.`, after: clear })
  const cancel = useSend((jobs: number[]) => call<Changed>('POST', 'terminals/jobs/cancel', { jobs }), { areas: ['terminals'], done: (r) => `${plural(r.count, 'job')} cancelled.`, after: clear })
  const ids = (l: TerminalJobRow[]) => l.map((j) => j.id)
  if (error && !data) return <>{bar}<Retry error={error} again={again} /></>
  return (
    <>
      <div className="row between tm-bar">
        {bar}
        <Newer n={held.newer} one="job" more="jobs" onShow={held.show} />
      </div>
      <Panel flush className={`tm-rows ${one ? 'tm-h204' : 'tm-h233'}`} foot={data && data.total > 100 ? <Pager page={page} total={data.total} onPage={onPage} /> : undefined}>
        <Table
          rows={shown}
          rowKey={(j) => j.id}
          loading={!data}
          stale={stale}
          selected={can('terminals.send') ? picked : undefined}
          onSelect={can('terminals.send') ? setPicked : undefined}
          empty={<Empty icon="list-checks" title={empty}>Jobs appear here when people are sent, faces are fetched or a terminal is asked for something.</Empty>}
          columns={[
            {
              key: 'job', head: 'Job', phone: 'title',
              cell: (j) => (
                <span className="row" style={{ gap: 10 }}>
                  <Icon name={kinds[j.kind].icon} size={19} className="muted" />
                  <span className="tm-two">
                    <span>{kinds[j.kind].label}</span>
                    {j.startAt && j.endAt && (
                      <small>
                        {showDay(j.startAt.slice(0, 10), 'short')} {j.startAt.slice(11, 16)} to {showDay(j.endAt.slice(0, 10), 'short')} {j.endAt.slice(11, 16)}
                      </small>
                    )}
                  </span>
                </span>
              ),
            },
            { key: 'person', head: 'Person', cell: (j) => (j.person ? <Person name={j.person} sub={j.empNo} src={file(j.photoId)} size={30} /> : <span className="faint">{j.deviceNo ? 'Someone of another unit' : 'Whole terminal'}</span>) },
            !one && { key: 'terminal', head: 'Terminal', cell: (j) => <Link className="link" to={`/terminals/${j.terminalId}`}>{j.terminal}</Link> },
            {
              key: 'state', head: 'State',
              cell: (j) => (
                <Pill tone={jobStates[j.state].tone} icon={jobStates[j.state].icon}>
                  {jobStates[j.state].label}
                </Pill>
              ),
            },
            {
              key: 'result', head: 'Result', width: '26%',
              cell: (j) => (
                <span className="tm-two tm-wrap">
                  <span>{j.result ?? (j.state === 'Waiting' ? 'Goes out when the terminal calls in' : j.state === 'Sent' ? 'The terminal is working on it' : (finished[j.kind] ?? 'Done'))}</span>
                  {j.nextTry && <small>Tried {plural(j.attempts, 'time')}, next after {moment(j.nextTry)}</small>}
                </span>
              ),
            },
            {
              key: 'when', head: 'Created',
              cell: (j) => (
                <span className="tm-two">
                  <span className="num">{moment(j.createdAt)}</span>
                  <small className="tm-by" title={j.by ?? undefined}>{j.by ?? 'By itself'}</small>
                </span>
              ),
            },
            { key: 'finished', head: 'Finished', phone: 'hide', cell: (j) => <span className="num">{moment(j.finishedAt)}</span> },
          ]}
        />
      </Panel>
      <BulkBar selected={picked} noun={picked.size === 1 ? 'job' : 'jobs'} onClear={clear}>
        <Button kind="quiet" icon="arrows-clockwise" disabled={!toRetry.length} busy={retry.isPending} onClick={() => retry.mutate(ids(toRetry))}>
          Try again
        </Button>
        <Button
          kind="danger-quiet"
          icon="x-circle"
          disabled={!toCancel.length}
          busy={cancel.isPending}
          onClick={async () => {
            if (await confirm({ title: `Cancel ${plural(toCancel.length, 'job')}?`, body: 'What was already done on the terminal stays. People whose sending is cancelled are not sent there again by themselves.', action: `Cancel ${plural(toCancel.length, 'job')}`, danger: true })) cancel.mutate(ids(toCancel))
          }}
        >
          Cancel
        </Button>
      </BulkBar>
    </>
  )
}
