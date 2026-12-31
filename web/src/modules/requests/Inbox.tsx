import { useState } from 'react'
import type { InboxPage, InboxView, RequestKind, RequestRow } from '@/api/requests'
import { fieldError, file, refresh, url } from '@/app/api'
import { useLive } from '@/app/live'
import { useSession } from '@/app/session'
import { today, addDays } from '@/lib/dates'
import { BulkBar, Button, type Column, Dialog, Empty, hhmm, Icon, IconButton, Note, Page, Panel, Person, Pill, RangeField, Table, Tabs, Tooltip } from '@/ui'
import { Apply } from './Apply'
import { Filters, useAddress, useFilters, usePages, Words } from './parts'
import { ANSWERS, askedFor, RequestDrawer, titleOf, useDecide } from './RequestDrawer'
import { daysWords, KINDS, kinds, names, num, peopleWord, since, span, stateWords, time, when } from './words'

/** Requests that wait for somebody, with what is needed to decide right in the row. */
export default function Inbox() {
  const a = useAddress()
  const me = useSession()
  const filters = useFilters()
  // those who only decide for their own people have no use for the other lists at first, but may look
  const view: InboxView = a.get('view') === 'open' ? 'Open' : a.get('view') === 'decided' ? 'Decided' : 'Mine'
  const kind = kinds.find((k) => k === a.get('kind')) as RequestKind | undefined
  const [from, to] = [a.get('from'), a.get('to')]
  const period = view === 'Decided' && from && to ? { from, to } : {}
  const list = usePages<InboxPage>('requests', { view, kind, ...filters, ...period })
  const [ticked, setTicked] = useState<Set<string | number>>(new Set())
  const [asking, setAsking] = useState<'Reject' | 'SendBack' | null>(null)
  const [applying, setApplying] = useState(false)
  const decide = useDecide(() => (setTicked(new Set()), setAsking(null)))
  const id = Number(a.get('id')) || null
  useLive('alert', () => void refresh('requests'))

  const { first } = list
  const choose = (changes: Parameters<typeof a.set>[0]) => (setTicked(new Set()), a.set(changes))
  const officer = me.can('requests.decide', 'time.view')
  const decided = view === 'Decided'
  const some = kind || filters.q || filters.unit.length || filters.department.length || from

  const columns: (Column<RequestRow> | false)[] = [
    { key: 'who', head: 'Person', width: 205, phone: 'title', cell: (r) => <Person name={r.name} sub={`${r.empNo}${r.department ? ` · ${r.department}` : ''}`} src={file(r.photoId)} /> },
    {
      key: 'what',
      head: 'Asks for',
      width: 250,
      cell: (r) => (
        <span className="rq-what" data-tone={KINDS[r.kind].tone}>
          <span className="rq-badge" data-small>
            <Icon name={KINDS[r.kind].icon} size={18} fill />
          </span>
          <span className="rq-two">
            <b>{r.cancelAsked ? `Cancel ${titleOf(r).toLowerCase()}` : titleOf(r)}</b>
            <small>
              {daysWords(r.firstDay, r.lastDay)} · {askedFor(r)}
            </small>
          </span>
        </span>
      ),
    },
    {
      key: 'why',
      head: 'Reason',
      cell: (r) => (
        <span className="rq-reason" title={r.reason}>
          {r.reason}
        </span>
      ),
    },
    !decided && { key: 'context', head: 'Good to know', width: 185, cell: (r) => <Context row={r} /> },
    decided
      ? { key: 'state', head: 'Result', width: 210, phone: 'end', cell: (r) => <Result row={r} /> }
      : {
          key: 'since',
          head: view === 'Mine' ? 'Waits' : 'Waits for',
          width: view === 'Mine' ? 90 : 135,
          phone: 'hide',
          cell: (r) =>
            view === 'Mine' ? (
              <span className="muted nowrap">{since(r.since)}</span>
            ) : (
              <span className="rq-two">
                <span className="truncate">{r.state === 'SentBack' ? 'An answer' : names(r.waitsFor, 1) || 'Nobody yet'}</span>
                <small>{since(r.since)}</small>
              </span>
            ),
        },
    !decided && {
      key: 'do',
      head: <span className="sr">Decide</span>,
      label: 'Decide',
      width: 152,
      align: 'right',
      cell: (r) =>
        r.mayDecide && !r.cancelAsked ? (
          <span className="rq-do">
            <Tooltip text="Open">
              <IconButton icon="caret-right" label={`Open the request of ${r.name}`} size="sm" onClick={() => a.set({ id: r.id })} />
            </Tooltip>
            <Button size="sm" kind="tint" icon="check" disabled={decide.isPending} onClick={() => decide.mutate({ ids: [r.id], decision: 'Approve', note: null })}>
              Approve
            </Button>
          </span>
        ) : (
          <Button size="sm" onClick={() => a.set({ id: r.id })}>
            {r.mayDecide ? 'Decide' : 'Open'}
          </Button>
        ),
    },
  ]

  return (
    <Page
      title="Requests"
      lead="What you approve here counts in the register at once."
      actions={
        <>
          <Button href={url('requests/export', { view, kind, ...filters, ...period })} icon="file-xls">
            Excel
          </Button>
          {me.can('requests.decide') && (
            <Button kind="primary" icon="plus" onClick={() => setApplying(true)}>
              For somebody
            </Button>
          )}
        </>
      }
    >
      <Tabs
        label="Which requests"
        value={view}
        onChange={(v) => choose({ view: v === 'Mine' ? null : v.toLowerCase(), kind: null })}
        tabs={[
          { value: 'Mine', label: 'Waiting for me', count: first?.mine ?? 0 },
          { value: 'Open', label: 'All waiting', count: first?.open ?? 0, hidden: !officer },
          { value: 'Decided', label: 'Decided' },
        ]}
      />
      <Filters>{decided && <RangeField size="sm" value={{ from: from ?? addDays(today(), -30), to: to ?? today() }} onChange={(r) => choose({ ...r })} max={addDays(today(), 366)} />}</Filters>
      <div className="rq-tabs-kind" role="group" aria-label="Kind of request">
        <button type="button" className="rq-chip" aria-pressed={!kind} onClick={() => choose({ kind: null })}>
          All kinds
        </button>
        {kinds.map((k) => (
          <button key={k} type="button" className="rq-chip" aria-pressed={kind === k} onClick={() => choose({ kind: kind === k ? null : k })}>
            <Icon name={KINDS[k].icon} size={16} />
            {KINDS[k].name}
            <span className="num rq-n">{num(first?.kinds.find((c) => c.kind === k)?.count ?? 0)}</span>
          </button>
        ))}
      </div>
      {list.error ? (
        <Note tone="absent" action={<Button size="sm" onClick={list.again}>Try again</Button>}>
          {list.error.message}
        </Note>
      ) : (
        <Panel flush>
          <Table
            rows={list.rows}
            columns={columns}
            rowKey={(r) => r.id}
            onRow={(r) => a.set({ id: r.id })}
            selected={decided ? undefined : ticked}
            onSelect={decided ? undefined : setTicked}
            loading={list.loading}
            stale={list.stale}
            onEnd={list.more}
            empty={
              <Empty
                icon={view === 'Mine' ? 'check-circle' : 'tray'}
                action={
                  view === 'Mine' && !some && officer && first?.open ? (
                    <Button onClick={() => choose({ view: 'open' })}>{first.open === 1 ? 'See the one that waits for others' : `See the ${num(first.open)} that wait for others`}</Button>
                  ) : undefined
                }
                title={some ? 'Nothing matches' : view === 'Mine' ? 'Nothing waits for you' : decided ? 'Nothing was decided yet' : 'Nothing is waiting'}>
                {some ? 'Try another kind, or remove a filter.' : view === 'Mine' ? 'New requests appear here by themselves.' : 'Requests that people send from their phone appear here.'}
              </Empty>
            }
          />
          {!list.complete && !list.loading && (
            <div className="rq-more">
              <Button kind="quiet" onClick={list.more}>
                Show more
              </Button>
            </div>
          )}
        </Panel>
      )}
      <BulkBar selected={ticked} onClear={() => setTicked(new Set())}>
        <Button size="sm" kind="danger-quiet" icon="x" onClick={() => setAsking('Reject')}>
          Reject
        </Button>
        <Button size="sm" kind="quiet" icon="question" onClick={() => setAsking('SendBack')}>
          Ask
        </Button>
        <Button size="sm" kind="primary" icon="check" busy={decide.isPending && !asking} onClick={() => decide.mutate({ ids: [...ticked] as number[], decision: 'Approve', note: null })}>
          Approve
        </Button>
      </BulkBar>
      {asking && <NoteDialog what={asking} people={ticked.size} error={fieldError(decide.error, 'note')} busy={decide.isPending} onClose={() => (setAsking(null), decide.reset())} onSend={(note) => decide.mutate({ ids: [...ticked] as number[], decision: asking, note })} />}
      {id && <RequestDrawer key={id} id={id} onClose={() => a.set({ id: null })} />}
      {applying && <Apply onClose={() => setApplying(false)} />}
    </Page>
  )
}

/** The facts somebody would look up before deciding. */
function Context({ row: r }: { row: RequestRow }) {
  const c = r.context
  const shift = c.shiftCode ? `Shift ${c.shiftCode}${c.shiftStart != null && c.shiftEnd != null ? ` ${hhmm(c.shiftStart)} to ${hhmm(c.shiftEnd)}` : ''}` : null
  const lines =
    r.kind === 'Leave' || r.kind === 'Duty'
      ? [c.leftAfter == null ? null : c.leftAfter < 0 ? <b className="rq-warn">{num(-c.leftAfter)} more than there is</b> : `${num(c.leftAfter)} left after this`, c.away ? `${peopleWord(c.away)} away as well` : 'Nobody else away']
      : [c.punches.length ? `Punches ${c.punches.map(time).join(', ')}` : r.firstDay <= today() ? 'No punch that day' : null, c.late || c.early ? [c.late && `${span(c.late)} late`, c.early && `left ${span(c.early)} early`].filter(Boolean).join(', ') : shift]
  return (
    <span className="rq-two rq-context">
      {lines.some(Boolean) ? lines.filter(Boolean).map((l, i) => <span key={i}>{l}</span>) : <span className="faint">–</span>}
    </span>
  )
}

function Result({ row: r }: { row: RequestRow }) {
  const s = stateWords(r.state, r.cancelAsked)
  return (
    <span className="rq-two">
      <span>
        <Pill tone={s.tone} icon={s.icon}>
          {s.text}
        </Pill>
      </span>
      {r.decidedBy && <small title={when(r.since)}>{r.decidedBy}</small>}
    </span>
  )
}

function NoteDialog({ what, people, error, busy, onClose, onSend }: { what: 'Reject' | 'SendBack'; people: number; error?: string; busy: boolean; onClose: () => void; onSend: (note: string) => void }) {
  const [note, setNote] = useState('')
  const several = people === 1 ? 'this request' : `${people} requests`
  return (
    <Dialog
      open
      title={what === 'Reject' ? `Reject ${several}?` : `Ask about ${several}?`}
      sub="Everybody concerned can read what you write."
      onClose={onClose}
      onSubmit={() => onSend(note)}
      footer={
        <>
          <Button kind="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button kind={what === 'Reject' ? 'danger' : 'primary'} submit busy={busy}>
            {what === 'Reject' ? 'Reject' : 'Send'}
          </Button>
        </>
      }
    >
      <Words label={what === 'Reject' ? 'Reason' : 'Your question'} value={note} onChange={setNote} options={ANSWERS[what]} error={error} autoFocus />
    </Dialog>
  )
}
