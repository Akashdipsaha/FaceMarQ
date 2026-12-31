import { useState } from 'react'
import type { BalanceImport, BalancePage, BalanceRow, CarryInput, CarryResult, GrantInput, LeaveLedger, LeaveTypeHead } from '@/api/requests'
import { call, fieldError, file, url, useApi, useChoices, useSend } from '@/app/api'
import { useFocus } from '@/app/focus-store'
import { useSession } from '@/app/session'
import { Avatar, BulkBar, Button, type Column, Combobox, confirm, Dialog, Drawer, Empty, FileDrop, Icon, IconButton, Menu, Meter, Note, NumberField, Panel, Person, Pill, Segmented, SelectField, Skeleton, Table, Tag } from '@/ui'
import { Filters, gap, Loading, PeoplePicker, useAddress, useFilters, usePages, usePreview, Words } from './parts'
import { days, daysWords, num, peopleWord, unitTree } from './words'

type Open = { kind: 'grant'; people: { id: number; name: string }[]; year: number } | { kind: 'carry' } | { kind: 'import' }

/** What everybody has left of each kind of leave in one year. */
export function Balances() {
  const a = useAddress()
  const me = useSession()
  const filters = useFilters()
  const asked = Number(a.get('year')) || undefined
  const list = usePages<BalancePage>('requests/leave/balances', { year: asked, ...filters })
  const [ticked, setTicked] = useState<Set<string | number>>(new Set())
  const [open, setOpen] = useState<Open | null>(null)
  const { first } = list
  const year = first?.year ?? asked
  const person = Number(a.get('person')) || null
  const may = me.can('leave.setup')
  const kept = first?.types.filter((t) => t.kept) ?? []
  const free = first?.types.filter((t) => !t.kept) ?? []
  const some = filters.q || filters.unit.length || filters.department.length
  const chosen = () => (list.rows ?? []).filter((r) => ticked.has(r.employeeId)).map((r) => ({ id: r.employeeId, name: r.name }))

  const columns: Column<BalanceRow>[] = [
    { key: 'who', head: 'Person', width: 250, phone: 'title', cell: (r) => <Person name={r.name} sub={r.empNo} src={file(r.photoId)} /> },
    { key: 'unit', head: 'Unit', phone: 'hide', cell: (r) => <span className="rq-two"><span className="truncate">{r.unit}</span><small className="truncate">{r.department}</small></span> },
    ...kept.map((t): Column<BalanceRow> => ({ key: `t${t.id}`, head: t.name, width: 150, cell: (r) => <Left row={r} type={t} /> })),
    ...(free.length ? [{ key: 'free', head: 'Other leave taken', width: 190, phone: 'hide', cell: (r) => <Taken row={r} types={free} /> } as Column<BalanceRow>] : []),
  ]
  return (
    <>
      <div className="rq-bar">
        <Filters>
          <div style={{ width: 130 }}>
            <SelectField size="sm" aria-label="Year" value={year ?? null} onChange={(y) => (setTicked(new Set()), a.set({ year: y }))} options={(first?.years ?? []).map((y) => ({ value: y.year, label: y.name }))} />
          </div>
        </Filters>
        <div className="row" style={{ gap: 8 }}>
          <Menu
            trigger={
              <Button icon="file-xls" iconEnd="caret-down">
                Excel
              </Button>
            }
            items={[
              { label: 'Download this list', icon: 'download-simple', onSelect: () => location.assign(url('requests/leave/balances/export', { year, ...filters })) },
              { separator: true, hidden: !may },
              { label: 'Read balances from a file', icon: 'upload-simple', onSelect: () => setOpen({ kind: 'import' }), hidden: !may },
            ]}
          />
          {may && (
            <Button icon="arrow-right" onClick={() => setOpen({ kind: 'carry' })}>
              Carry over
            </Button>
          )}
        </div>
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
            rowKey={(r) => r.employeeId}
            onRow={(r) => a.set({ person: r.employeeId })}
            selected={may ? ticked : undefined}
            onSelect={may ? setTicked : undefined}
            loading={list.loading}
            stale={list.stale}
            empty={
              <Empty icon="users-three" title={some ? 'Nobody matches' : 'Nobody works here yet'}>
                {some ? 'Try a shorter word, or remove a filter.' : 'Add people first, then their leave appears here.'}
              </Empty>
            }
          />
          {list.rows && list.rows.length > 0 && (
            <div className="rq-more">
              <span className="muted sm num">
                {num(list.rows.length)} of {peopleWord(list.total ?? 0)}
              </span>
              {!list.complete && (
                <Button kind="quiet" size="sm" onClick={list.more}>
                  Show more
                </Button>
              )}
            </div>
          )}
        </Panel>
      )}
      <BulkBar selected={ticked} noun="chosen" onClear={() => setTicked(new Set())}>
        <Button size="sm" kind="primary" icon="plus-circle" onClick={() => setOpen({ kind: 'grant', people: chosen(), year: year! })}>
          Give or take days
        </Button>
      </BulkBar>
      {person && <Ledger id={person} year={year} onClose={() => a.set({ person: null })} onGrant={(p) => setOpen({ kind: 'grant', people: [p], year: year! })} />}
      {open?.kind === 'grant' && <GrantDialog people={open.people} year={open.year} years={first?.years ?? []} types={kept} onClose={() => setOpen(null)} onDone={() => setTicked(new Set())} />}
      {open?.kind === 'carry' && <CarryDialog years={first?.years ?? []} year={(year ?? 0) - 1} types={kept} onClose={() => setOpen(null)} />}
      {open?.kind === 'import' && <ImportDrawer year={year!} years={first?.years ?? []} onClose={() => setOpen(null)} />}
    </>
  )
}

function Left({ row, type }: { row: BalanceRow; type: LeaveTypeHead }) {
  const f = row.figures.find((x) => x.typeId === type.id)
  if (!f) return null
  return (
    <span className="rq-left">
      <span className="num">
        <b className={(f.left ?? 0) < 0 ? 'rq-warn' : undefined}>{num(f.left)}</b>
        <span className="faint"> of {num(f.given)}</span>
        {f.waiting > 0 && <small className="rq-waits">{num(f.waiting)} asked</small>}
      </span>
      <Meter value={Math.max(0, f.left ?? 0)} max={Math.max(1, f.given ?? 0)} label={`${type.name} left`} tone={(f.left ?? 0) < 0 ? 'absent' : 'leave'} />
    </span>
  )
}
function Taken({ row, types }: { row: BalanceRow; types: LeaveTypeHead[] }) {
  const some = types.flatMap((t) => ((f) => (f && f.taken > 0 ? [`${t.code} ${num(f.taken)}`] : []))(row.figures.find((x) => x.typeId === t.id)))
  return some.length ? <span className="num">{some.join(', ')}</span> : <span className="faint">–</span>
}

/** Every entry behind the figures of one person. */
function Ledger({ id, year, onClose, onGrant }: { id: number; year?: number; onClose: () => void; onGrant: (p: { id: number; name: string }) => void }) {
  const me = useSession()
  const may = me.can('leave.setup')
  const { data: d, error } = useApi<LeaveLedger>(`requests/leave/people/${id}`, { year })
  const remove = useSend((grant: number) => call('DELETE', `requests/leave/grants/${grant}`), { areas: ['requests', 'me'], done: 'Entry removed' })
  return (
    <Drawer
      open
      onClose={onClose}
      width={560}
      lead={d && <Avatar name={d.name} src={file(d.photoId)} size={44} />}
      title={d?.name ?? 'Leave'}
      sub={d && `${d.empNo} · ${d.unit} · ${d.yearName}`}
      footer={
        may && d ? (
          <Button kind="primary" icon="plus-circle" onClick={() => onGrant({ id: d.employeeId, name: d.name })}>
            Give or take days
          </Button>
        ) : undefined
      }
    >
      {error && <Note tone="absent">{error.message}</Note>}
      {!d && !error && <Loading />}
      {d && (
        <div className="stack" style={gap(24)}>
          <div className="rq-cards">
            {d.types.map((t) => {
              const f = d.figures.find((x) => x.typeId === t.id)!
              return !t.kept && !f.taken && !f.waiting ? null : (
                <div key={t.id} className="stack" style={gap(6)}>
                  <span className="muted sm">{t.name}</span>
                  <span className="num rq-big">
                    {t.kept ? num(f.left) : num(f.taken)}
                    <small> {t.kept ? `of ${num(f.given)} left` : 'taken'}</small>
                  </span>
                  {t.kept && <Meter value={Math.max(0, f.left ?? 0)} max={Math.max(1, f.given ?? 0)} label={`${t.name} left`} tone={(f.left ?? 0) < 0 ? 'absent' : 'leave'} />}
                  <small className="faint num">
                    {t.kept ? `${num(f.taken)} taken` : ''}
                    {f.waiting > 0 ? `${t.kept ? ', ' : ''}${num(f.waiting)} asked for` : ''}
                  </small>
                </div>
              )
            })}
          </div>
          <section className="stack" style={gap(8)}>
            <h4>Given</h4>
            <ul className="rq-lines">
              {d.yearly.filter((y) => y.days > 0).map((y) => (
                <li key={`y${y.typeId}`}>
                  <Tag>{y.code}</Tag>
                  <span className="grow">Every year</span>
                  <b className="num">+{num(y.days)}</b>
                  {may && <span className="rq-nob" />}
                </li>
              ))}
              {d.grants.map((g) => (
                <li key={g.id}>
                  <Tag>{g.code}</Tag>
                  <span className="grow">{g.note ?? 'Without a note'}</span>
                  <b className="num">{g.days > 0 ? `+${num(g.days)}` : `−${num(-g.days)}`}</b>
                  {may && (
                    <IconButton
                      icon="trash"
                      size="sm"
                      label="Remove this entry"
                      onClick={async () => {
                        if (await confirm({ title: 'Remove this entry?', body: `${g.days > 0 ? `${days(g.days)} given` : `${days(-g.days)} taken away`}: ${g.note ?? 'without a note'}. The balance changes at once.`, action: 'Remove', danger: true })) remove.mutate(g.id)
                      }}
                    />
                  )}
                </li>
              ))}
            </ul>
            {!d.grants.length && !d.yearly.some((y) => y.days > 0) && <p className="muted">Nothing was given for this year.</p>}
          </section>
          <section className="stack" style={gap(8)}>
            <h4>Taken and asked for</h4>
            {d.taken.length ? (
              <ul className="rq-lines">
                {d.taken.map((t) => (
                  <li key={t.requestId}>
                    <Tag>{t.code}</Tag>
                    <span className="grow rq-two">
                      <span>{daysWords(t.firstDay, t.lastDay)}</span>
                      <small className="truncate">{t.reason}</small>
                    </span>
                    {t.waiting && <Pill tone="late">Waiting</Pill>}
                    <b className="num">{num(t.days)}</b>
                  </li>
                ))}
              </ul>
            ) : (
              <p className="muted">No leave in this year.</p>
            )}
          </section>
        </div>
      )}
    </Drawer>
  )
}

const typeOptions = (types: LeaveTypeHead[]) => types.map((t) => ({ value: t.id, label: t.name }))
const yearOptions = (years: { year: number; name: string }[]) => years.map((y) => ({ value: y.year, label: y.name }))

function GrantDialog({ people, year, years, types, onClose, onDone }: { people: { id: number; name: string }[]; year: number; years: { year: number; name: string }[]; types: LeaveTypeHead[]; onClose: () => void; onDone: () => void }) {
  const [way, setWay] = useState<'give' | 'take'>('give')
  const [who, setWho] = useState(people.map((p) => p.id))
  const [x, set] = useState({ leaveTypeId: types[0]?.id ?? null, year, days: null as number | null, note: '' })
  const body: GrantInput = { ...x, employeeIds: who, days: x.days == null ? null : way === 'take' ? -x.days : x.days }
  const send = useSend(() => call('POST', 'requests/leave/grants', body), { areas: ['requests', 'me'], done: way === 'give' ? 'Days given' : 'Days taken away', after: () => (onDone(), onClose()) })
  const change = (part: Partial<typeof x>) => (set({ ...x, ...part }), send.reset())
  return (
    <Dialog
      open
      title="Give or take days"
      width={500}
      onClose={onClose}
      dirty={x.days != null || !!x.note}
      onSubmit={() => send.mutate()}
      footer={
        <>
          <Button kind="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button kind="primary" submit busy={send.isPending}>
            {way === 'give' ? 'Give' : 'Take away'}
          </Button>
        </>
      }
    >
      <div className="stack" style={gap(18)}>
        <PeoplePicker multiple label="For" value={who} known={people} onChange={(v) => (setWho(v), send.reset())} error={fieldError(send.error, 'employeeIds')} />
        <Segmented label="Give or take" value={way} onChange={(v) => (setWay(v), send.reset())} options={[{ value: 'give', label: 'Give days', icon: 'plus-circle' }, { value: 'take', label: 'Take away or pay out', icon: 'minus-circle' }]} />
        <div className="fields" style={{ '--min': '130px' } as React.CSSProperties}>
          <SelectField label="Leave" value={x.leaveTypeId} onChange={(leaveTypeId) => change({ leaveTypeId })} options={typeOptions(types)} error={fieldError(send.error, 'leaveTypeId')} />
          <SelectField label="Year" value={x.year} onChange={(y) => change({ year: y })} options={yearOptions(years)} error={fieldError(send.error, 'year')} />
          <NumberField label="Days" value={x.days} onChange={(d) => change({ days: d })} min={0} max={366} step={0.5} error={fieldError(send.error, 'days')} />
        </div>
        <Words label="Note" value={x.note} onChange={(note) => change({ note })} options={way === 'give' ? ['Worked on a day off', 'Correction', 'Special leave'] : ['Paid out', 'Lapsed', 'Correction']} error={fieldError(send.error, 'note')} placeholder="Shown to the person" />
      </div>
    </Dialog>
  )
}

function CarryDialog({ years, year, types, onClose }: { years: { year: number; name: string }[]; year: number; types: LeaveTypeHead[]; onClose: () => void }) {
  const lists = useChoices()
  const focus = useFocus()
  const past = years.slice(0, -1)
  const [x, set] = useState<CarryInput>({ fromYear: past.some((y) => y.year === year) ? year : (past.at(-1)?.year ?? year), leaveTypeId: types[0]?.id ?? null, atMost: null, unitIds: focus ? [focus] : [], preview: true })
  const look = usePreview<CarryResult>('requests/leave/carry', x.leaveTypeId ? x : null)
  const send = useSend(() => call<CarryResult>('POST', 'requests/leave/carry', { ...x, preview: false }), { areas: ['requests', 'me'], done: (r) => `${days(r.days)} carried over for ${peopleWord(r.people)}`, after: onClose })
  const change = (part: Partial<CarryInput>) => (set({ ...x, ...part }), send.reset())
  const error = send.error ?? look.error
  const next = years.find((y) => y.year === x.fromYear + 1)?.name ?? x.fromYear + 1
  const r = look.data
  return (
    <Dialog
      open
      title="Carry over what is left"
      sub="Unused days move into the next year. Days that still wait for a decision stay."
      width={500}
      onClose={onClose}
      onSubmit={() => send.mutate()}
      footer={
        <>
          <Button kind="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button kind="primary" submit busy={send.isPending} disabled={!r?.people || !!look.error || look.busy}>
            Carry over
          </Button>
        </>
      }
    >
      <div className="stack" style={gap(18)}>
        <div className="fields" style={{ '--min': '130px' } as React.CSSProperties}>
          <SelectField label="Leave" value={x.leaveTypeId} onChange={(leaveTypeId) => change({ leaveTypeId })} options={typeOptions(types)} error={fieldError(error, 'leaveTypeId')} />
          <SelectField label="Out of" value={x.fromYear} onChange={(fromYear) => change({ fromYear })} options={yearOptions(past)} error={fieldError(error, 'fromYear')} />
          <NumberField label="At most" optional value={x.atMost} onChange={(atMost) => change({ atMost })} min={0} max={366} step={0.5} suffix="days" error={fieldError(error, 'atMost')} />
        </div>
        <Combobox multiple label="Units" allLabel="All units" noun="units" options={unitTree(lists?.units)} value={x.unitIds ?? []} onChange={(unitIds) => change({ unitIds })} />
        <div className="rq-check" data-busy={look.busy || undefined}>
          <Icon name="arrow-right" size={18} />
          {r ? (
            <span>
              <b>{r.people ? `${days(r.days)} for ${peopleWord(r.people)}, into ${next}` : 'Nothing to carry over'}</b>
              <br />
              <span className="muted">
                {[r.capped > 0 && `${peopleWord(r.capped)} had more than allowed; the rest lapses`, r.already > 0 && `${peopleWord(r.already)} done before, left alone`].filter(Boolean).join('. ') || 'This can be done once per year and kind of leave.'}
              </span>
            </span>
          ) : (
            <span className="grow">
              <Skeleton w="60%" h={14} />
            </span>
          )}
        </div>
      </div>
    </Dialog>
  )
}

function ImportDrawer({ year: at, years, onClose }: { year: number; years: { year: number; name: string }[]; onClose: () => void }) {
  const [year, setYear] = useState(at)
  const [chosen, setChosen] = useState<File | null>(null)
  const form = (f: File, save: boolean) => {
    const d = new FormData()
    d.append('file', f)
    d.append('year', String(year))
    d.append('save', String(save))
    return d
  }
  const check = useSend((f: File) => call<BalanceImport>('POST', 'requests/leave/import', form(f, false)), { after: (_, f) => setChosen(f) })
  const save = useSend(() => call<BalanceImport>('POST', 'requests/leave/import', form(chosen!, true)), { areas: ['requests', 'me'], done: (r) => `Balances of ${peopleWord(r.good)} set`, after: onClose })
  const d = chosen ? check.data : undefined
  return (
    <Drawer
      open
      onClose={onClose}
      width={640}
      title="Balances from Excel"
      sub="Write what each person has left. The difference is added as an entry of its own."
      footer={
        d ? (
          <>
            <Button kind="quiet" onClick={() => (setChosen(null), check.reset())}>
              Another file
            </Button>
            <Button kind="primary" busy={save.isPending} disabled={!d.good} onClick={() => save.mutate()}>
              {d.good ? `Set ${peopleWord(d.good)}` : 'Nothing to set'}
            </Button>
          </>
        ) : undefined
      }
    >
      <div className="stack" style={gap(20)}>
        {!d && (
          <>
            <div className="row wrap" style={{ alignItems: 'flex-end' }}>
              <div style={{ width: 160 }}>
                <SelectField label="Year" value={year} onChange={setYear} options={yearOptions(years)} />
              </div>
              <Button icon="file-arrow-down" href={url('requests/leave/import/template', { year })}>
                Get the file
              </Button>
            </div>
            <p className="muted">The file lists everybody with what is known now. Change the figures, save it and bring it back. Empty cells stay as they are.</p>
            <FileDrop accept=".xlsx" title="Drop the filled-in file here" hint="Excel file, .xlsx" busy={check.isPending} onFile={(f) => check.mutate(f)} />
          </>
        )}
        {d && (
          <>
            <div className="row wrap" style={{ gap: 8 }}>
              <Pill tone="ok" icon="check-circle">
                {peopleWord(d.good)} will change
              </Pill>
              {d.unchanged > 0 && <Pill>{peopleWord(d.unchanged)} stay as they are</Pill>}
              {d.bad > 0 && (
                <Pill tone="absent" icon="warning-circle">
                  {d.bad} {d.bad === 1 ? 'row is' : 'rows are'} left out
                </Pill>
              )}
            </div>
            <ul className="rq-lines">
              {d.rows
                .filter((r) => r.problem || r.values.length)
                .map((r) => (
                  <li key={r.line}>
                    <span className="faint num sm rq-line-no">Row {r.line}</span>
                    <span className="grow rq-two">
                      <b>{r.name ?? (r.empNo || 'No number')}</b>
                      {r.problem ? <small className="rq-warn">{r.problem}</small> : <small className="num">{r.values.map((v) => `${v.code} ${num(v.before)} → ${num(v.after)}`).join(', ')}</small>}
                    </span>
                  </li>
                ))}
            </ul>
            {d.good + d.bad > 300 && <p className="muted sm">Only the first 300 rows are listed. All of them count.</p>}
          </>
        )}
      </div>
    </Drawer>
  )
}
