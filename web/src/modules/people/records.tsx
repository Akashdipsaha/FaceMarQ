import { useState } from 'react'
import type { DocumentInput, DocumentKind, DocumentRow, HistoryRow, OnTerminal, PeopleChanged, PersonRow, PersonRule, PersonTerminal, PersonUnits, RuleInput } from '@/api/people'
import { call, fieldError, useApi, useChoices, useSend } from '@/app/api'
import { useSession } from '@/app/session'
import { getZone, showDay, today } from '@/lib/dates'
import { Button, confirm, DateField, Drawer, Empty, IconButton, Panel, Pill, SelectField, Skeleton, Table, TextArea, TextField, type Tone } from '@/ui'
import { Foot } from './Details'
import { RuleForm } from './RuleForm'
import { documents, hours, newRule, options, reasons, ruleWords, untilWords } from './words'

type Result<T> = { data?: T; error: { message: string } | null; refetch: () => unknown }

/** Waiting, failed and empty look the same on every tab. */
function Shown<T>({ of: q, empty, children }: { of: Result<T[]>; empty: React.ReactNode; children: (rows: T[]) => React.ReactNode }) {
  if (q.error)
    return (
      <Empty icon="warning-circle" title="This could not be loaded" action={<Button onClick={() => void q.refetch()}>Try again</Button>}>
        {q.error.message}
      </Empty>
    )
  if (!q.data)
    return (
      <div className="stack">
        <Skeleton h={44} />
        <Skeleton h={44} />
      </div>
    )
  return q.data.length ? children(q.data) : empty
}

/* ----------------------------------------------------------- working rules */

const asInput = (r: PersonRule, replaces: string | null): RuleInput => ({ since: replaces ?? today(), mode: r.mode, shiftId: r.shiftId, autoGroupId: r.autoGroupId, rest: r.rest, holidayGroupId: r.holidayGroupId, hours: r.hours, lateApplies: r.lateApplies, overtimeApplies: r.overtimeApplies, onePunchIsEnough: r.onePunchIsEnough, earlyArrivalCounts: r.earlyArrivalCounts, replaces })

export function RulesTab({ id, person }: { id: number; person: PersonRow }) {
  const { can } = useSession()
  const [edit, setEdit] = useState<RuleInput | null>(null)
  const query = useApi<PersonRule[]>(`people/${id}/rules`)
  const remove = useSend<string, PeopleChanged>((since) => call('DELETE', `people/${id}/rules/${since}`), { areas: ['people', 'tasks'], done: 'Rule deleted. The one before it applies again' })
  const now = query.data?.find((r) => r.since <= today())
  const change = can('people.edit') && person.state === 'Active'
  return (
    <Panel
      title="Working rules"
      sub="Which shift, days off and ways of counting apply, and since when"
      actions={
        change && (
          <Button icon="plus" onClick={() => setEdit(now ? asInput(now, null) : { ...newRule, since: today() })}>
            Change from a date
          </Button>
        )
      }
    >
      <Shown of={query} empty={<Empty icon="clock" title="No working rule yet">Without a rule no days can be worked out.</Empty>}>
        {(rows) => (
          <ol className="timeline">
            {rows.map((r) => (
              <li key={r.since} data-now={r === now || undefined}>
                <div>
                  <div className="when">
                    From {showDay(r.since)}
                    {r === now && <Pill tone="brand">Applies now</Pill>}
                    {r.since > today() && <Pill tone="holiday">Planned</Pill>}
                  </div>
                  <h3>{ruleWords(r)}</h3>
                  <p>
                    {[
                      hours[r.hours].label,
                      r.lateApplies ? 'late arrival counts' : 'late arrival does not count',
                      r.overtimeApplies ? 'overtime counts' : 'no overtime',
                      r.onePunchIsEnough && 'one punch is enough',
                      r.earlyArrivalCounts && 'time before the shift counts',
                      r.holidayGroup && `holidays: ${r.holidayGroup}`,
                    ]
                      .filter(Boolean)
                      .join(', ')}
                  </p>
                </div>
                {change && (
                  <div className="row" style={{ gap: 2 }}>
                    <IconButton size="sm" icon="pencil-simple" label="Correct this entry" onClick={() => setEdit(asInput(r, r.since))} />
                    {rows.length > 1 && (
                      <IconButton
                        size="sm"
                        icon="trash"
                        label="Delete this entry"
                        onClick={() => void confirm({ title: `Delete the rule from ${showDay(r.since)}?`, body: r.since > today() ? 'It has not begun yet, so no day changes.' : 'The rule before it applies again, and the days since then are worked out again. Closed months stay as they are.', action: 'Delete rule', danger: true }).then((ok) => ok && remove.mutate(r.since))}
                      />
                    )}
                  </div>
                )}
              </li>
            ))}
          </ol>
        )}
      </Shown>
      {edit && <RuleDrawer id={id} name={person.name} start={edit} onClose={() => setEdit(null)} />}
    </Panel>
  )
}

function RuleDrawer({ id, name, start, onClose }: { id: number; name: string; start: RuleInput; onClose: () => void }) {
  const choices = useChoices()
  const [rule, setRule] = useState(start)
  const send = useSend<void, PeopleChanged>(() => call('PUT', `people/${id}/rules`, rule), { areas: ['people', 'tasks'], done: (r) => (r.taskId ? 'Working rule saved. The days are being worked out in the background' : 'Working rule saved'), after: onClose })
  return (
    <Drawer open title={start.replaces ? `Correct the rule from ${showDay(start.replaces)}` : `New working rule for ${name}`} width={600} dirty={JSON.stringify(rule) !== JSON.stringify(start)} onClose={onClose} onSubmit={() => send.mutate()} footer={<Foot onClose={onClose} busy={send.isPending} action="Save rule" />}>
      <RuleForm value={rule} onChange={setRule} error={send.error} choices={choices} dated />
    </Drawer>
  )
}

/* ------------------------------------------------------------------- units */

export function UnitsTab({ id, person, onMove }: { id: number; person: PersonRow; onMove?: () => void }) {
  const { can } = useSession()
  const query = useApi<PersonUnits>(`people/${id}/units`)
  const undo = useSend<string>((since) => call('DELETE', `people/${id}/units/${since}`), { areas: ['people', 'tasks'], done: 'Transfer undone' })
  const units = query.data?.units
  const now = units?.find((u) => u.since <= today())
  return (
    <div className="profile-grid" data-even>
      <Panel
        title="Units"
        sub={`Now in ${person.unit}`}
        actions={
          onMove && (
            <Button icon="swap" onClick={onMove}>
              Transfer
            </Button>
          )
        }
      >
        <Shown of={{ ...query, data: units }} empty={<Empty icon="buildings" title="No unit is recorded" />}>
          {(rows) => (
            <ol className="timeline">
              {rows.map((u, i) => (
                <li key={u.since} data-now={u === now || undefined}>
                  <div>
                    <div className="when">
                      {i === rows.length - 1 ? 'Joined' : 'From'} {showDay(u.since)}
                      {u.since > today() && <Pill tone="holiday">Planned</Pill>}
                    </div>
                    <h3>{u.unit}</h3>
                    {(u.note || u.by) && <p>{[u.note, u.by && `Entered by ${u.by}`].filter(Boolean).join('. ')}</p>}
                  </div>
                  {i < rows.length - 1 && can('people.move') && person.state === 'Active' && (
                    <IconButton
                      size="sm"
                      icon="arrow-counter-clockwise"
                      label={u.since > today() ? 'Cancel this transfer' : 'Undo this transfer'}
                      onClick={() => void confirm({ title: `${u.since > today() ? 'Cancel' : 'Undo'} the transfer to ${u.unit}?`, body: u.since > today() ? 'It has not happened yet, so nothing else changes.' : `The days since ${showDay(u.since)} go back to the unit before it.`, action: u.since > today() ? 'Cancel transfer' : 'Undo transfer', danger: true }).then((ok) => ok && undo.mutate(u.since))}
                    />
                  )}
                </li>
              ))}
            </ol>
          )}
        </Shown>
      </Panel>
      {!!query.data?.leavings.length && (
        <Panel title="Times they left">
          <ul className="lines">
            {query.data.leavings.map((l) => (
              <li key={l.leftOn}>
                <div className="grow">
                  <b>
                    {showDay(l.leftOn)}, {reasons[l.reason].toLowerCase()}
                  </b>
                  <span>{[l.note, l.returnedOn && `Returned on ${showDay(l.returnedOn)}`].filter(Boolean).join('. ')}</span>
                </div>
              </li>
            ))}
          </ul>
        </Panel>
      )}
    </div>
  )
}

/* --------------------------------------------------------------- documents */

export function DocumentsTab({ id }: { id: number }) {
  const { can } = useSession()
  const [edit, setEdit] = useState<DocumentRow | 'new' | null>(null)
  const query = useApi<DocumentRow[]>(`people/${id}/documents`)
  const remove = useSend<number>((doc) => call('DELETE', `people/${id}/documents/${doc}`), { areas: ['people'], done: 'Document deleted' })
  const add = can('people.edit') && (
    <Button icon="plus" onClick={() => setEdit('new')}>
      Add a document
    </Button>
  )
  return (
    <Panel title="Documents" sub="FaceMarQ reminds you 30 days before one of them ends" flush actions={!!query.data?.length && add}>
      {query.error || !query.data?.length ? (
        <div className="panel-body">
          <Shown of={query} empty={<Empty icon="file-text" title="No documents yet" action={add}>Medical checks, police verification, safety training, licences: enter until when they are valid, and you are reminded in time.</Empty>}>
            {() => null}
          </Shown>
        </div>
      ) : (
        <Table
          rows={query.data}
          rowKey={(d) => d.id}
          columns={[
            {
              key: 'kind',
              head: 'Document',
              phone: 'title',
              cell: (d) => (
                <span className="two">
                  <b>{documents[d.kind]}</b>
                  {d.note && <small>{d.note}</small>}
                </span>
              ),
            },
            { key: 'number', head: 'Number', cell: (d) => d.number ?? <span className="faint">–</span> },
            { key: 'from', head: 'Valid from', cell: (d) => showDay(d.validFrom) },
            { key: 'until', head: 'Valid until', cell: (d) => <b className="num">{showDay(d.validUntil)}</b> },
            { key: 'state', head: 'State', phone: 'end', cell: (d) => (d.replaced ? <Pill>Replaced</Pill> : <Pill tone={untilWords(d.validUntil).tone}>{untilWords(d.validUntil).label}</Pill>) },
            can('people.edit') && {
              key: 'do',
              head: <span className="sr">Actions</span>,
              align: 'right',
              cell: (d) => (
                <span className="row" style={{ gap: 2, justifyContent: 'flex-end' }}>
                  <IconButton size="sm" icon="pencil-simple" label="Edit" onClick={() => setEdit(d)} />
                  <IconButton size="sm" icon="trash" label="Delete" onClick={() => void confirm({ title: `Delete this ${documents[d.kind].toLowerCase()}?`, body: `Valid until ${showDay(d.validUntil)}. If a newer one exists, you can also simply leave this one.`, action: 'Delete document', danger: true }).then((ok) => ok && remove.mutate(d.id))} />
                </span>
              ),
            },
          ]}
        />
      )}
      {edit && <DocumentDrawer id={id} row={edit === 'new' ? null : edit} onClose={() => setEdit(null)} />}
    </Panel>
  )
}

function DocumentDrawer({ id, row, onClose }: { id: number; row: DocumentRow | null; onClose: () => void }) {
  const [start] = useState<DocumentInput>(() => ({ kind: row?.kind ?? 'Medical', number: row?.number ?? '', validFrom: row?.validFrom ?? null, validUntil: row?.validUntil ?? null, note: row?.note ?? '' }))
  const [form, setForm] = useState(start)
  const send = useSend<void>(() => call(row ? 'PUT' : 'POST', `people/${id}/documents${row ? `/${row.id}` : ''}`, form), { areas: ['people'], done: 'Document saved', after: onClose })
  return (
    <Drawer open title={row ? 'Edit document' : 'Add a document'} width={460} dirty={JSON.stringify(form) !== JSON.stringify(start)} onClose={onClose} onSubmit={() => send.mutate()} footer={<Foot onClose={onClose} busy={send.isPending} />}>
      <div className="stack">
        <SelectField<DocumentKind> label="Kind" value={form.kind} onChange={(kind) => setForm({ ...form, kind })} options={options(documents)} />
        <TextField label="Number" optional value={form.number ?? ''} onChange={(number) => setForm({ ...form, number })} error={fieldError(send.error, 'number')} />
        <div className="fields">
          <DateField label="Valid from" optional value={form.validFrom} onChange={(validFrom) => setForm({ ...form, validFrom })} error={fieldError(send.error, 'validFrom')} />
          <DateField label="Valid until" value={form.validUntil} onChange={(validUntil) => setForm({ ...form, validUntil })} error={fieldError(send.error, 'validUntil')} />
        </div>
        <TextArea label="Note" optional rows={2} value={form.note ?? ''} onChange={(note) => setForm({ ...form, note })} error={fieldError(send.error, 'note')} />
      </div>
    </Drawer>
  )
}

/* --------------------------------------------------------------- terminals */

const states: Record<OnTerminal, [string, Tone | undefined]> = { Wanted: ['On its way', 'late'], Present: ['Known', 'ok'], Removing: ['Being removed', 'away'], Failed: ['Failed', 'absent'] }

export function TerminalsTab({ id, person }: { id: number; person: PersonRow }) {
  const query = useApi<PersonTerminal[]>(`people/${id}/terminals`, {}, { every: 15_000 })
  const { can } = useSession()
  const off = useSend<number>((terminal) => call('DELETE', `people/${id}/terminals/${terminal}`), { areas: ['people', 'terminals'], done: 'Will be taken off when the device calls in' })
  return (
    <Panel title="Devices" sub="Where this person can punch" flush>
      {query.error || !query.data?.length ? (
        <div className="panel-body">
          <Shown of={query} empty={<Empty icon="device-tablet" title="No device knows this person">{person.state === 'Left' ? 'People who left are taken off the devices.' : 'They are sent to the devices of their unit when their face is enrolled, or from the page Devices.'}</Empty>}>
            {() => null}
          </Shown>
        </div>
      ) : (
        <Table
          rows={query.data}
          rowKey={(t) => t.terminalId}
          columns={[
            {
              key: 'name',
              head: 'Device',
              phone: 'title',
              cell: (t) => (
                <span className="two">
                  <b>{t.terminal}</b>
                  <small>{t.unit}</small>
                </span>
              ),
            },
            { key: 'state', head: 'Person', cell: (t) => <Pill tone={states[t.state][1]}>{states[t.state][0]}</Pill> },
            { key: 'face', head: 'Face', cell: (t) => (t.hasFace ? 'On the device' : <Pill tone="miss">Not there</Pill>) },
            { key: 'reach', head: 'Connection', cell: (t) => (t.reachable ? 'Connected' : <span className="muted">Not connected{t.waiting ? ', a command is waiting' : ''}</span>) },
            { key: 'at', head: 'Last change', cell: (t) => <span className="num nowrap">{moment(t.updatedAt)}</span> },
            can('terminals.send') && {
              key: 'do',
              head: '',
              align: 'right',
              phone: 'end',
              cell: (t) =>
                !t.kiosk &&
                t.state !== 'Removing' && (
                  <Button
                    size="sm"
                    kind="quiet"
                    busy={off.isPending && off.variables === t.terminalId}
                    onClick={async () => {
                      if (await confirm({ title: `Take ${person.name} off ${t.terminal}?`, body: 'They can no longer punch there, and are not sent there again by themselves. Other devices and all punches stay as they are.', action: 'Take off', danger: true })) off.mutate(t.terminalId)
                    }}
                  >
                    Take off
                  </Button>
                ),
            },
          ]}
        />
      )}
    </Panel>
  )
}

/** A moment of the server's clock, shown in the company's time zone. */
const moment = (at: string) => new Intl.DateTimeFormat('en-GB', { timeZone: getZone(), day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' }).format(new Date(at)).replace(',', '')

/* ----------------------------------------------------------------- history */

const names: Record<string, string> = {
  From: 'From', Unit: 'Unit',
  EmpNo: 'Employee number', DeviceNo: 'Device number', CardNo: 'Card number', Name: 'Name', Gender: 'Gender', BirthDate: 'Birth date', JoinDate: 'Joining date', Email: 'E-mail', Phone: 'Phone', MayPunchByPhone: 'Phone punches', UnitId: 'Unit',
  DepartmentId: 'Department', DesignationId: 'Designation', GradeId: 'Grade', BatchId: 'Batch', CategoryId: 'Category', State: 'State', LeftOn: 'Last day', LeftReason: 'Reason', BlockedFrom: 'Blocked from', BlockedUntil: 'Blocked until', BlockReason: 'Reason of the block',
  Since: 'From', Mode: 'Shift rule', ShiftId: 'Shift', AutoGroupId: 'Automatic shifts', Rest: 'Weekly offs', HolidayGroupId: 'Holiday calendar', Hours: 'Working hours', LateApplies: 'Late counts', OvertimeApplies: 'Overtime counts', OnePunchIsEnough: 'One punch is enough', EarlyArrivalCounts: 'Early arrival counts',
  Kind: 'Kind', Number: 'Number', ValidFrom: 'Valid from', ValidUntil: 'Valid until', Note: 'Note', FatherName: "Father's or husband's name", Address: 'Address', EmergencyContact: 'Emergency contact', PfNo: 'PF number', EsiNo: 'ESI number', Uan: 'UAN', PanNo: 'PAN', AadhaarLast4: 'Aadhaar number', MaritalStatus: 'Marital status', BloodGroup: 'Blood group',
}
const plain = (v: string) => (/^\d{4}-\d\d-\d\d$/.test(v) ? showDay(v) : v)

export function HistoryTab({ id }: { id: number }) {
  const [page, setPage] = useState(1)
  const { data, error, isLoading, refetch } = useApi<{ rows: HistoryRow[]; total: number }>(`people/${id}/history`, { page })
  const pages = Math.max(1, Math.ceil((data?.total ?? 0) / 30))
  return (
    <Panel
      title="History"
      sub="Who changed what, and when. Nobody can edit this list"
      foot={
        pages > 1 && (
          <>
            <span className="num">
              Page {page} of {pages}
            </span>
            <div className="row" style={{ gap: 4 }}>
              <IconButton size="sm" icon="caret-left" label="Newer" disabled={page <= 1} onClick={() => setPage(page - 1)} />
              <IconButton size="sm" icon="caret-right" label="Older" disabled={page >= pages} onClick={() => setPage(page + 1)} />
            </div>
          </>
        )
      }
    >
      <Shown of={{ data: isLoading ? undefined : data?.rows, error, refetch }} empty={<Empty icon="clock-counter-clockwise" title="No changes yet">Every change from now on is listed here.</Empty>}>
        {(rows) => (
          <ol className="timeline">
            {rows.map((h) => (
              <li key={h.id}>
                <div className="grow">
                  <div className="when">
                    {moment(h.at)}, {h.by}
                  </div>
                  <h3>
                    {h.action === 'Looked at' ? 'Looked at the private details' : h.what === 'Details' ? (h.action === 'Changed' || h.action === 'Added' ? `${h.action} ${h.action === 'Added' ? 'this person' : 'details'}` : h.action) : `${h.action} ${h.what.charAt(0).toLowerCase()}${h.what.slice(1)}`}
                  </h3>
                  {h.values.length > 0 && (
                    <ul className="changes">
                      {h.values.map(([field, before, after]) => (
                        <li key={field}>
                          {names[field!] ?? field}: {before && <s>{plain(before)}</s>} {before && after && 'to'} {after ? <b>{plain(after)}</b> : before && 'removed'}
                        </li>
                      ))}
                    </ul>
                  )}
                </div>
              </li>
            ))}
          </ol>
        )}
      </Shown>
    </Panel>
  )
}
