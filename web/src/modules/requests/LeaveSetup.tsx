import { type ReactNode, useEffect, useState } from 'react'
import type { DeciderRule, DeciderRuleInput, DeciderTest, DeciderUser, LeaveRules, LeaveTypeInput, LeaveTypeRow } from '@/api/requests'
import { call, fieldError, useApi, useChoices, useSend } from '@/app/api'
import { firstOf, monthOf, today } from '@/lib/dates'
import { Button, type Choice, Combobox, confirm, DateField, Dialog, Drawer, Empty, Icon, IconButton, Note, NumberField, Page, Panel, Pill, Segmented, SelectField, Skeleton, Switch, Table, Tabs, Tag, TextField } from '@/ui'
import { gap, Loading, PeoplePicker, useAddress } from './parts'
import { days, names, num, peopleWord, unitTree } from './words'

type Tab = 'kinds' | 'deciders' | 'rules'
const LEAD: Record<Tab, string> = {
  kinds: 'What people can ask for, and how many days they get every year.',
  deciders: 'The most exact rule wins: a person, then a department, then a unit.',
  rules: 'How leave is counted everywhere.',
}

export default function LeaveSetup() {
  const a = useAddress()
  const tab: Tab = a.get('tab') === 'deciders' ? 'deciders' : a.get('tab') === 'rules' ? 'rules' : 'kinds'
  const [type, setType] = useState<LeaveTypeRow | 'new' | null>(null)
  const [rule, setRule] = useState<DeciderRule | 'new' | null>(null)
  return (
    <Page
      title="Leave setup"
      lead={LEAD[tab]}
      actions={
        tab === 'kinds' ? (
          <Button kind="primary" icon="plus" onClick={() => setType('new')}>
            Kind of leave
          </Button>
        ) : tab === 'deciders' ? (
          <Button kind="primary" icon="plus" onClick={() => setRule('new')}>
            Add a rule
          </Button>
        ) : undefined
      }
    >
      <Tabs
        label="Leave setup"
        value={tab}
        onChange={(v) => a.set({ tab: v === 'kinds' ? null : v })}
        tabs={[
          { value: 'kinds', label: 'Kinds of leave' },
          { value: 'deciders', label: 'Who decides' },
          { value: 'rules', label: 'House rules' },
        ]}
      />
      {tab === 'kinds' && <Kinds onOpen={setType} />}
      {tab === 'deciders' && <Deciders onOpen={setRule} />}
      {tab === 'rules' && <HouseRules />}
      {type && <TypeDialog type={type === 'new' ? null : type} onClose={() => setType(null)} />}
      {rule && <RuleDrawer rule={rule === 'new' ? null : rule} onClose={() => setRule(null)} />}
    </Page>
  )
}

/* ------------------------------------------------------------------ kinds of leave */

function Kinds({ onOpen }: { onOpen: (t: LeaveTypeRow) => void }) {
  const { data, error, isLoading } = useApi<LeaveTypeRow[]>('requests/setup/types')
  if (error) return <Note tone="absent">{error.message}</Note>
  return (
    <Panel flush>
      <Table
        rows={data}
        loading={isLoading}
        rowKey={(t) => t.id}
        onRow={onOpen}
        empty={
          <Empty icon="suitcase-rolling" title="No kind of leave yet">
            Add the first one, such as casual or sick leave.
          </Empty>
        }
        columns={[
          { key: 'name', head: 'Name', phone: 'title', cell: (t) => <b className={t.archived ? 'faint' : undefined}>{t.name}</b> },
          { key: 'code', head: 'Code', width: 100, cell: (t) => <Tag>{t.code}</Tag> },
          { key: 'days', head: 'Every year', width: 170, cell: (t) => (t.daysPerYear == null ? <span className="faint">No balance</span> : <span className="num">{days(t.daysPerYear)}</span>) },
          { key: 'paid', head: 'Pay', width: 130, cell: (t) => (t.paid ? 'Paid' : 'Not paid') },
          { key: 'used', head: 'Requests', width: 120, align: 'right', cell: (t) => <span className="num">{num(t.requests)}</span> },
          { key: 'state', head: 'State', width: 130, phone: 'end', cell: (t) => (t.archived ? <Pill>Not in use</Pill> : <Pill tone="ok">In use</Pill>) },
        ]}
      />
    </Panel>
  )
}

function TypeDialog({ type, onClose }: { type: LeaveTypeRow | null; onClose: () => void }) {
  const [x, set] = useState<LeaveTypeInput>(type ? { code: type.code, name: type.name, paid: type.paid, daysPerYear: type.daysPerYear, archived: type.archived, paidFrom: null } : { code: '', name: '', paid: true, daysPerYear: null, archived: false, paidFrom: null })
  const turned = !!type && type.requests > 0 && x.paid !== type.paid
  const [kept, setKept] = useState(type ? type.daysPerYear != null : true)
  const send = useSend(() => call(type ? 'PUT' : 'POST', `requests/setup/types${type ? `/${type.id}` : ''}`, { ...x, daysPerYear: kept ? (x.daysPerYear ?? 0) : null, paidFrom: turned ? x.paidFrom : null }), { areas: ['requests', 'me', 'choices', 'tasks'], done: 'Saved', after: onClose })
  const change = (part: Partial<LeaveTypeInput>) => (set({ ...x, ...part }), send.reset())
  return (
    <Dialog
      open
      title={type ? type.name : 'New kind of leave'}
      width={460}
      onClose={onClose}
      onSubmit={() => send.mutate()}
      footer={
        <>
          <Button kind="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button kind="primary" submit busy={send.isPending}>
            Save
          </Button>
        </>
      }
    >
      <div className="stack" style={gap(18)}>
        <div className="rq-name-code">
          <TextField label="Name" value={x.name ?? ''} onChange={(name) => change({ name })} error={fieldError(send.error, 'name')} data-autofocus maxLength={80} />
          <TextField label="Code" value={x.code ?? ''} onChange={(code) => change({ code: code.toUpperCase() })} error={fieldError(send.error, 'code')} maxLength={6} />
        </div>
        <p className="faint sm">The code is printed in registers, so keep it short.</p>
        <Switch checked={x.paid} onChange={(paid) => change({ paid, paidFrom: x.paidFrom ?? firstOf(monthOf(today())) })} label="Paid" hint="These days count as paid days" />
        {turned && <DateField label="Counts from" hint="Days from here on are worked out again. Closed months do not change." value={x.paidFrom} onChange={(paidFrom) => change({ paidFrom })} max={today()} error={fieldError(send.error, 'paidFrom')} />}
        <Switch checked={kept} onChange={(on) => (setKept(on), send.reset())} label="Keep a balance" hint="People see what is left, and cannot ask for more" />
        <NumberField label="Days every year" value={kept ? x.daysPerYear : null} onChange={(daysPerYear) => change({ daysPerYear })} min={0} max={366} step={0.5} disabled={!kept} hint="With 0, people only have what you give them" error={fieldError(send.error, 'daysPerYear')} />
        {type && <Switch checked={!x.archived} onChange={(on) => change({ archived: !on })} label="In use" hint="Switched off, nobody can ask for it. What was taken stays." />}
      </div>
    </Dialog>
  )
}

/* --------------------------------------------------------------------- who decides */

const scopeOf = (r: { employeeId: number | null; departmentId: number | null; unitId: number | null }) => `${r.employeeId ?? ''}/${r.departmentId ?? ''}/${r.unitId ?? ''}`

function Deciders({ onOpen }: { onOpen: (r: DeciderRule) => void }) {
  const { data, error } = useApi<DeciderRule[]>('requests/setup/deciders')
  const remove = useSend((r: DeciderRule) => call('POST', 'requests/setup/deciders/remove', { employeeId: r.employeeId, departmentId: r.departmentId, unitId: r.unitId }), { areas: ['requests'], done: 'Rule removed' })
  return (
    <div className="split">
      <Panel title="Rules" sub="Whoever may decide on all requests of a unit can step in at any time.">
        {error && <Note tone="absent">{error.message}</Note>}
        {!data && !error && <Loading rows={3} h={64} />}
        {data && !data.length && (
          <Empty icon="user-list" title="No rule yet">
            Until there is one, requests wait for the people who may decide on everything.
          </Empty>
        )}
        <ul className="rq-rules">
          {data?.map((r) => (
            <li key={scopeOf(r)}>
              <span className="rq-badge" data-tone="brand">
                <Icon name={r.employeeId ? 'user' : r.departmentId ? 'users-three' : r.unitId ? 'buildings' : 'globe-hemisphere-east'} size={20} fill />
              </span>
              <div className="grow">
                <b>{r.scope}</b>
                <div className="muted sm">{[r.detail, r.employeeId ? null : peopleWord(r.people)].filter(Boolean).join(' · ')}</div>
                <Chain rule={r} />
              </div>
              <div className="row" style={{ gap: 2 }}>
                <IconButton icon="pencil-simple" size="sm" label={`Change the rule for ${r.scope}`} onClick={() => onOpen(r)} />
                <IconButton
                  icon="trash"
                  size="sm"
                  label={`Remove the rule for ${r.scope}`}
                  onClick={async () => {
                    if (await confirm({ title: 'Remove this rule?', body: `Requests of ${r.scope} then follow the next rule that fits, those that wait now included.`, action: 'Remove', danger: true })) remove.mutate(r)
                  }}
                />
              </div>
            </li>
          ))}
        </ul>
      </Panel>
      <Tester />
    </div>
  )
}

const Chain = ({ rule }: { rule: DeciderRule }) => (
  <ol className="rq-chain">
    {rule.levels.map((l, i) => (
      <li key={l.level}>
        {i > 0 && <Icon name="arrow-right" size={15} className="faint" />}
        <span>
          {l.users.map((u, n) => (
            <span key={u.id} className={u.canSignIn ? undefined : 'rq-gone'} title={u.canSignIn ? u.role : 'Cannot sign in any more, so this person is passed over'}>
              {n > 0 && ' or '}
              {u.name}
            </span>
          ))}
        </span>
      </li>
    ))}
  </ol>
)

/** Answers the question everybody asks after changing a rule. */
function Tester() {
  const [who, setWho] = useState<number[]>([])
  const { data: d, isFetching } = useApi<DeciderTest>(who.length ? `requests/setup/deciders/for/${who[0]}` : null)
  return (
    <Panel title="Who decides for this person?">
      <div className="stack rq-tester" style={gap(16)}>
        <PeoplePicker label="Person" value={who} onChange={setWho} />
        {!who.length && <p className="muted">Choose somebody and see where their next request goes.</p>}
        {who.length > 0 && !d && isFetching && <Skeleton h={90} r={10} />}
        {who.length > 0 && d && (
          <>
            {d.rule ? (
              <ol className="rq-levels">
                {d.rule.levels.map((l) => (
                  <li key={l.level} data-now={l.level === d.rule!.levels[0]!.level || undefined}>
                    <span className="rq-level num">{l.level}</span>
                    <span>{names(l.users.map((u) => u.name), 5)}</span>
                  </li>
                ))}
              </ol>
            ) : (
              <Note tone="late">No rule fits, so nobody is told by name. The people below can decide.</Note>
            )}
            {d.rule && (
              <p className="muted sm">
                By the rule for {d.rule.scope}.{d.overruled.length > 0 && ` It comes before the one for ${d.overruled.join(' and ')}.`}
                {d.skipsSelf && ` ${d.name} is left out, because nobody decides on their own request.`}
              </p>
            )}
            <div className="stack" style={gap(4)}>
              <h4>Can step in</h4>
              <p className="muted">{d.alsoMay.length ? d.alsoMay.join('; ') : 'Nobody else'}</p>
            </div>
          </>
        )}
      </div>
    </Panel>
  )
}

function RuleDrawer({ rule, onClose }: { rule: DeciderRule | null; onClose: () => void }) {
  const lists = useChoices()
  const [reach, setReach] = useState<'group' | 'person'>(rule?.employeeId ? 'person' : 'group')
  const [who, setWho] = useState<number[]>(rule?.employeeId ? [rule.employeeId] : [])
  const [unit, setUnit] = useState<number | null>(rule?.unitId ?? null)
  const [department, setDepartment] = useState<number | null>(rule?.departmentId ?? null)
  const [levels, setLevels] = useState<number[][]>(rule?.levels.map((l) => l.users.map((u) => u.id)) ?? [[]])
  const [known] = useState(() => new Map<number, DeciderUser>(rule?.levels.flatMap((l) => l.users).map((u) => [u.id, u])))
  const body: DeciderRuleInput = { employeeId: reach === 'person' ? (who[0] ?? 0) : null, unitId: reach === 'group' ? unit : null, departmentId: reach === 'group' ? department : null, levels, isNew: !rule }
  const [missing, setMissing] = useState(false)
  const send = useSend(() => call('PUT', 'requests/setup/deciders', body), { areas: ['requests'], done: 'Rule saved', after: onClose })
  const put = (i: number, ids: number[]) => (setLevels(levels.map((l, n) => (n === i ? ids : l))), send.reset())
  return (
    <Drawer
      open
      onClose={onClose}
      width={520}
      title={rule ? `Rule for ${rule.scope}` : 'New rule'}
      sub="Everybody in a level is told, and the first answer counts."
      dirty={JSON.stringify(levels) !== JSON.stringify(rule?.levels.map((l) => l.users.map((u) => u.id)) ?? [[]])}
      onSubmit={() => (reach === 'person' && !who.length ? setMissing(true) : send.mutate())}
      footer={
        <>
          <Button kind="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button kind="primary" submit busy={send.isPending}>
            Save
          </Button>
        </>
      }
    >
      <div className="stack" style={gap(22)}>
        {!rule && (
          <section className="stack" style={gap(14)}>
            <h4>For whom</h4>
            <Segmented label="For whom" value={reach} onChange={(v) => (setReach(v), setMissing(false), send.reset())} options={[{ value: 'group', label: 'Unit or department', icon: 'buildings' }, { value: 'person', label: 'One person', icon: 'user' }]} />
            {reach === 'person' ? (
              <PeoplePicker label="Person" value={who} onChange={(v) => (setWho(v), setMissing(false))} error={missing ? 'Choose the person this rule is for.' : undefined} />
            ) : (
              <div className="fields">
                <Combobox clearable label="Unit" placeholder="All units" options={unitTree(lists?.units)} value={unit} onChange={(v) => (setUnit(v), send.reset())} />
                <Combobox clearable label="Department" placeholder="All departments" options={(lists?.departments ?? []).map((d) => ({ value: d.id, label: d.name }))} value={department} onChange={(v) => (setDepartment(v), send.reset())} />
              </div>
            )}
            {fieldError(send.error, 'scope') && <ErrorText>{fieldError(send.error, 'scope')}</ErrorText>}
          </section>
        )}
        <section className="stack" style={gap(14)}>
          <h4>Who decides</h4>
          {levels.map((l, i) => (
            <div key={i} className="rq-level-edit">
              <span className="rq-level num">{i + 1}</span>
              <UserPicker label={i === 0 ? 'First' : i === levels.length - 1 ? 'Last' : 'Then'} value={l} known={known} onChange={(v) => put(i, v)} />
              <IconButton icon="trash" size="sm" label={`Remove level ${i + 1}`} disabled={levels.length === 1} onClick={() => (setLevels(levels.filter((_, n) => n !== i)), send.reset())} />
            </div>
          ))}
          {fieldError(send.error, 'levels') && <ErrorText>{fieldError(send.error, 'levels')}</ErrorText>}
          <div>
            <Button size="sm" icon="plus" disabled={levels.length >= 5 || !levels.at(-1)!.length} onClick={() => setLevels([...levels, []])}>
              Somebody after that
            </Button>
          </div>
          <p className="faint sm">When a level does not answer for five days, the next one may decide too.</p>
        </section>
      </div>
    </Drawer>
  )
}

const ErrorText = ({ children }: { children: ReactNode }) => (
  <span className="err rq-err" role="alert">
    <Icon name="warning-circle" size={16} fill />
    {children}
  </span>
)

function UserPicker({ label, value, known, onChange }: { label: string; value: number[]; known: Map<number, DeciderUser>; onChange: (v: number[]) => void }) {
  const [q, setQ] = useState('')
  const [text, setText] = useState('')
  useEffect(() => {
    const t = setTimeout(() => setText(q), 200)
    return () => clearTimeout(t)
  }, [q])
  const { data, isFetching } = useApi<DeciderUser[]>('requests/setup/deciders/users', { q: text })
  for (const u of data ?? []) known.set(u.id, u)
  const option = (u: DeciderUser): Choice<number> => ({ value: u.id, label: u.name, hint: u.canSignIn ? u.role : 'Cannot sign in' })
  const options = [...value.filter((id) => !data?.some((u) => u.id === id)).flatMap((id) => (known.has(id) ? [option(known.get(id)!)] : [])), ...(data ?? []).map(option)]
  return <Combobox multiple className="grow" label={label} noun="people" placeholder="Choose who decides" emptyText="No such user. Add the account under Users first." options={options} value={value} onChange={onChange} onSearch={setQ} loading={isFetching} />
}

/* ---------------------------------------------------------------------- house rules */

const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'].map((label, i) => ({ value: i + 1, label }))

function HouseRules() {
  const { data, error } = useApi<LeaveRules>('requests/setup/rules')
  const [x, set] = useState<LeaveRules | null>(null)
  useEffect(() => void (data && set(data)), [data])
  const send = useSend(() => call('PUT', 'requests/setup/rules', x), { areas: ['requests', 'me'], done: 'Rules saved' })
  if (error) return <Note tone="absent">{error.message}</Note>
  const changed = !!x && !!data && JSON.stringify(x) !== JSON.stringify(data)
  return (
    <Panel
      className="rq-house"
      foot={
        <div className="row end grow">
          <Button kind="quiet" disabled={!changed} onClick={() => set(data!)}>
            Undo
          </Button>
          <Button kind="primary" disabled={!changed} busy={send.isPending} onClick={() => send.mutate()}>
            Save
          </Button>
        </div>
      }
    >
      {x ? (
        <div className="stack" style={gap(22)}>
          <Switch checked={x.countDaysOff} onChange={(countDaysOff) => set({ ...x, countDaysOff })} label="Days off inside a leave count too" hint="Otherwise weekly offs and holidays between two leave days use up no leave." />
          <Switch checked={x.overdraw} onChange={(overdraw) => set({ ...x, overdraw })} label="More than the balance is allowed" hint="Otherwise nobody can ask for more than is left. The person who decides is warned either way." />
          <Switch checked={x.partYear} onChange={(partYear) => set({ ...x, partYear })} label="New people get a part of the yearly days" hint="By the months left in the year they join, in steps of half a day." />
          <div style={{ maxWidth: 260 }}>
            <SelectField label="The leave year starts in" value={x.yearStarts} onChange={(yearStarts) => set({ ...x, yearStarts })} options={MONTHS} error={fieldError(send.error, 'yearStarts')} />
          </div>
          <Note tone="late">These rules also work backwards: balances are counted anew with them. Days that are already approved stay as they were written.</Note>
        </div>
      ) : (
        <Loading />
      )}
    </Panel>
  )
}
