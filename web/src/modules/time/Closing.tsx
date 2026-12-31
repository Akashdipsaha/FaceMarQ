import { useMemo, useState } from 'react'
import { Link } from 'react-router'
import type { ClosingEvent, ClosingMonth, ClosingRow, Counted, TaskStarted } from '@/api/time'
import type { TaskInfo } from '@/api/platform'
import { call, fieldError, useApi, useChoices, useSend } from '@/app/api'
import { useFocus } from '@/app/focus-store'
import { screens } from '@/app/screens'
import { useSession } from '@/app/session'
import { addDays, addMonths, firstOf, lastOf, monthOf, showDay, showMonth, today } from '@/lib/dates'
import { BulkBar, Button, Combobox, Dialog, Drawer, Empty, Icon, Meter, MonthStepper, Note, Page, Panel, Pill, type Range, RangeField, Skeleton, Table, TextArea, count } from '@/ui'
import { peopleWord, ReasonField, TaskBar, useAddress, tree, usePreview, when } from './parts.tsx'

const open = (u: ClosingRow) => u.requests + u.issues + u.waiting + u.single + u.silent.length

export default function Closing() {
  const me = useSession()
  const a = useAddress()
  const month = a.get('month') ?? addMonths(monthOf(today()), -1)
  const { data, error, isPlaceholderData } = useApi<ClosingMonth>('time/closing', { month })
  const [picked, setPicked] = useState<Set<string | number>>(new Set())
  const [asking, setAsking] = useState<{ what: 'close' | 'reopen'; units: ClosingRow[] } | null>(null)
  const [history, setHistory] = useState<ClosingRow | null>(null)
  const may = me.can('time.lock')
  // a unit without people and without anything open has no days to close
  const rows = data?.units.filter((u) => u.people || u.closedAt || open(u))
  const closed = rows?.filter((u) => u.closedAt).length ?? 0
  const chosen = rows?.filter((u) => picked.has(u.unitId)) ?? []
  const requests = screens.find((s) => /requests$/.test(s.path))
  const range = `from=${firstOf(month)}&to=${lastOf(month) < today() ? lastOf(month) : today()}`

  const check = (n: number, words: [string, string], to?: string) =>
    n ? (
      to ? (
        <Link className="time-todo-item" data-stop to={to}>
          <Icon name="warning-circle" size={17} />
          {count(n)} {n === 1 ? words[0] : words[1]}
        </Link>
      ) : (
        <span className="time-todo-item">
          <Icon name="warning-circle" size={17} />
          {count(n)} {n === 1 ? words[0] : words[1]}
        </span>
      )
    ) : null

  return (
    <Page
      wide
      title="Closing months"
      lead="A closed month cannot change any more: no corrections, no roster, no new figures. Close it when payroll takes over."
      actions={<MonthStepper value={month} onChange={(m) => (setPicked(new Set()), a.set({ month: m }))} />}
    >
      {data && !data.over && <Note>{showMonth(month)} is still running. It can be closed from {showDay(addDays(lastOf(month), 1))} on.</Note>}
      {error ? (
        <Note tone="absent">{error.message}</Note>
      ) : (
        <Panel flush title={showMonth(month)} sub={rows && (closed === rows.length && rows.length ? 'Closed everywhere' : `${closed} of ${rows.length} units closed`)}>
          <Table
            rows={rows}
            loading={!data}
            stale={isPlaceholderData}
            rowKey={(u) => u.unitId}
            onRow={setHistory}
            selected={may ? picked : undefined}
            onSelect={may ? setPicked : undefined}
            columns={[
              { key: 'unit', head: 'Unit', phone: 'title', width: 220, cell: (u) => <span className="time-two-lines"><b>{u.unit}</b><span className="sm faint">{peopleWord(u.people)}</span></span> },
              {
                key: 'state',
                head: 'State',
                phone: 'end',
                width: 210,
                cell: (u) =>
                  u.closedAt ? (
                    <span className="time-two-lines">
                      <Pill tone="brand" icon="lock-key">
                        Closed
                      </Pill>
                      <span className="sm faint">
                        {u.closedBy ?? 'FaceMarQ'}, {when(u.closedAt)}
                      </span>
                    </span>
                  ) : (
                    <Pill>Open</Pill>
                  ),
              },
              {
                key: 'checks',
                head: 'Before closing',
                cell: (u) =>
                  open(u) ? (
                    <span className="time-checks-line">
                      {check(u.requests, ['request open', 'requests open'], requests && `/${requests.path}?view=open&unit=${u.unitId}`)}
                      {check(u.issues, ['punch not counted', 'punches not counted'], `/time/exceptions?${range}&unit=${u.unitId}`)}
                      {check(u.waiting, ['punch to approve', 'punches to approve'], `/time/exceptions?tab=waiting&${range}&unit=${u.unitId}`)}
                      {check(u.single, ['day with one punch', 'days with one punch'], `/time/exceptions?tab=single&${range}&unit=${u.unitId}`)}
                      {!!u.silent.length && (
                        <span className="time-todo-item" title={u.silent.map((t) => `${t.name}: ${t.lastSeen ? `last heard ${when(t.lastSeen)}` : 'never heard'}`).join('\n')}>
                          <Icon name="wifi-slash" size={17} />
                          {u.silent.length === 1 ? `${u.silent[0]!.name} is silent` : `${u.silent.length} terminals are silent`}
                        </span>
                      )}
                    </span>
                  ) : (
                    <span className="time-todo-item" data-ok>
                      <Icon name="check-circle" size={17} />
                      Everything is done
                    </span>
                  ),
              },
              may && {
                key: 'do',
                head: '',
                label: 'Action',
                align: 'right' as const,
                width: 130,
                cell: (u: ClosingRow) =>
                  u.closedAt ? (
                    <Button size="sm" kind="quiet" icon="lock-open" onClick={() => setAsking({ what: 'reopen', units: [u] })}>
                      Reopen
                    </Button>
                  ) : (
                    <Button size="sm" icon="lock-key" disabled={!data?.over} onClick={() => setAsking({ what: 'close', units: [u] })}>
                      Close
                    </Button>
                  ),
              },
            ]}
            empty={
              <Empty icon="calendar-blank" title={`No attendance in ${showMonth(month)}`}>
                There is nothing to close for this month.
              </Empty>
            }
          />
        </Panel>
      )}
      <BulkBar selected={picked} noun={picked.size === 1 ? 'unit' : 'units'} onClear={() => setPicked(new Set())}>
        <Button size="sm" kind="quiet" icon="lock-key" disabled={!data?.over || !chosen.some((u) => !u.closedAt)} onClick={() => setAsking({ what: 'close', units: chosen.filter((u) => !u.closedAt) })}>
          Close
        </Button>
        <Button size="sm" kind="quiet" icon="lock-open" disabled={!chosen.some((u) => u.closedAt)} onClick={() => setAsking({ what: 'reopen', units: chosen.filter((u) => u.closedAt) })}>
          Reopen
        </Button>
      </BulkBar>
      <Recalculate month={month} />
      {asking && (
        <Ask
          {...asking}
          month={month}
          onClose={() => setAsking(null)}
          onDone={() => {
            setAsking(null)
            setPicked(new Set())
          }}
        />
      )}
      {history && <History unit={history} month={month} onClose={() => setHistory(null)} />}
    </Page>
  )
}

function Ask({ what, units, month, onClose, onDone }: { what: 'close' | 'reopen'; units: ClosingRow[]; month: string; onClose: () => void; onDone: () => void }) {
  const [note, setNote] = useState('')
  const left = units.filter(open)
  const names = units.length > 3 ? `${units.length} units` : units.map((u) => u.unit).join(', ')
  const send = useSend(() => call<Counted>('POST', what === 'close' ? 'time/closing' : 'time/closing/reopen', { unitIds: units.map((u) => u.unitId), month, note: note || null }), { areas: ['time'], done: `${showMonth(month)} ${what === 'close' ? 'closed' : 'reopened'} for ${names}`, after: onDone })
  return (
    <Dialog
      open
      onClose={onClose}
      title={what === 'close' ? `Close ${showMonth(month)}?` : `Reopen ${showMonth(month)}?`}
      sub={names}
      onSubmit={() => send.mutate()}
      footer={
        <>
          <Button kind="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button kind="primary" submit busy={send.isPending}>
            {what === 'close' ? 'Close month' : 'Reopen month'}
          </Button>
        </>
      }
    >
      <div className="stack">
        {what === 'close' ? (
          <>
            {left.length ? (
              <Note tone="late">
                {left.length === 1 ? `${left[0]!.unit} still has something open` : `${left.length} units still have something open`}. Days with one punch only stay unpaid, and requests can no longer be decided for this month.
              </Note>
            ) : (
              <Note tone="ok">Nothing is open. The month can be closed.</Note>
            )}
            <TextArea label="Note" optional value={note} onChange={setNote} maxLength={500} />
          </>
        ) : (
          <>
            <p className="muted">Corrections, roster and recalculation can change the days again, and reports may then differ from what payroll received.</p>
            <ReasonField value={note} onChange={setNote} error={fieldError(send.error, 'reason')} options={['Late correction', 'A terminal sent punches late', 'Closed by mistake']} />
          </>
        )}
      </div>
    </Dialog>
  )
}

function History({ unit, month, onClose }: { unit: ClosingRow; month: string; onClose: () => void }) {
  const { data, error } = useApi<ClosingEvent[]>('time/closing/history', { unitId: unit.unitId, month })
  return (
    <Drawer open onClose={onClose} title={unit.unit} sub={showMonth(month)}>
      <div className="stack">
        <h3>Closed and reopened</h3>
        {error ? (
          <Note tone="absent">{error.message}</Note>
        ) : !data ? (
          <Skeleton h={90} />
        ) : !data.length ? (
          <p className="muted">This month was never closed here.</p>
        ) : (
          <ul className="time-corrections">
            {data.map((e) => (
              <li key={e.at}>
                <Icon name={e.action === 'Closed' ? 'lock-key' : 'lock-open'} size={18} />
                <span>
                  <b>{e.action}</b>
                  {e.reason && <span className="muted">. {e.reason}</span>}
                  <span className="faint sm" style={{ display: 'block' }}>
                    {e.by}, {when(e.at)}
                  </span>
                </span>
              </li>
            ))}
          </ul>
        )}
        {!!unit.silent.length && (
          <>
            <h3>Silent terminals</h3>
            <p className="muted sm">They may still hold punches of this month.</p>
            <ul className="time-why">
              {unit.silent.map((t) => (
                <li key={t.name}>
                  {t.name}, {t.lastSeen ? `last heard ${when(t.lastSeen)}` : 'never heard'}
                </li>
              ))}
            </ul>
          </>
        )}
      </div>
    </Drawer>
  )
}

function Recalculate({ month }: { month: string }) {
  // a form that changes things knows every unit, so that "All units" is true
  const lists = useChoices()
  const units = useMemo(() => tree(lists?.units ?? []), [lists])
  const end = lastOf(month) < today() ? lastOf(month) : today()
  const [range, setRange] = useState<Range | null>(null)
  const period = range ?? { from: firstOf(month), to: end }
  const focus = useFocus()
  const [chosen, setChosen] = useState<number[]>(focus ? [focus] : [])
  const body = { from: period.from, to: period.to, unitIds: chosen.length ? chosen : null, shiftId: null, autoGroupId: null, calendarIds: null }
  const { data } = usePreview<Counted>('time/recalculate/count', body)
  const [task, setTask] = useState<number | null>(null)
  const start = useSend(() => call<TaskStarted>('POST', 'time/recalculate', body), { areas: ['tasks'], after: (t) => setTask(t.taskId) })
  const tasks = useApi<TaskInfo[]>('tasks', {}, { every: task ? 2000 : undefined })
  const old = tasks.data?.filter((t) => t.kind === 'recalculate' && t.id !== task).slice(0, 5) ?? []
  return (
    <Panel title="Work out days again" sub="Needed after shifts, holidays or rules changed for days that have passed. New punches and corrections are worked out by themselves.">
      <div className="stack">
        <div className="row wrap" style={{ gap: 12, alignItems: 'flex-end' }}>
          <RangeField label="Period" value={period} onChange={setRange} maxDays={800} />
          <div style={{ width: 240 }}>
            <Combobox label="Units" multiple allLabel="All units" noun="units" options={units} value={chosen} onChange={setChosen} />
          </div>
          <Button icon="arrows-clockwise" busy={start.isPending} disabled={!data?.count} onClick={() => start.mutate()}>
            {data ? `Work out ${peopleWord(data.count)}` : 'Work out again'}
          </Button>
        </div>
        {start.error?.field && <Note tone="absent">{start.error.message}</Note>}
        <p className="sm faint">Closed months stay as they are.</p>
        {task && <TaskBar id={task} />}
        {!!old.length && (
          <ul className="time-corrections">
            {old.map((t) => (
              <li key={t.id}>
                <Icon name={t.state === 'Failed' ? 'warning-circle' : t.state === 'Running' ? 'hourglass' : 'check-circle'} size={18} />
                <span className="grow">
                  {t.state === 'Done' ? (t.message ?? t.title) : t.title}
                  <span className="faint sm" style={{ display: 'block' }}>
                    {when(t.startedAt)}
                  </span>
                  {t.state === 'Running' && <Meter label="Progress" value={t.done} max={Math.max(1, t.total)} />}
                </span>
              </li>
            ))}
          </ul>
        )}
      </div>
    </Panel>
  )
}
