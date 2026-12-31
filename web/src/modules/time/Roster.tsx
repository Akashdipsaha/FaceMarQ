import { useCallback, useEffect, useMemo, useState } from 'react'
import type { RosterChange, RosterPattern, RosterProposal, RosterRow, RosterSaved, PatternStep } from '@/api/time'
import type { ShiftChoice } from '@/api/platform'
import { call, fieldError, url, useApi, useChoices, useSend } from '@/app/api'
import { useSession } from '@/app/session'
import { type Day, addDays, addMonths, daysBetween, eachDay, firstOf, lastOf, monthOf, showDay, showRange, today, weekStart } from '@/lib/dates'
import { Button, Checkbox, DateField, Dialog, Empty, FileDrop, hhmm, IconButton, Menu, MonthStepper, Note, NumberField, Page, Popover, Segmented, SelectField, Switch, TextField, confirm, count, toast } from '@/ui'
import { type Block, blockOf, Grid, type GridCell } from './Grid.tsx'
import { days as daysWord, FilterBar, peopleWord, useAddress, usePages, usePeopleFilters } from './parts.tsx'

type Paged = { rows: RosterRow[]; total: number }
type Pending = ReadonlyMap<string, RosterChange>
type Plan = { kind: 'rest' } | { kind: 'shift'; id: number } | { kind: 'usual' }

const RULE_REST = 1
const HOLIDAY = 2
const CLOSED = 4
const AUTO = 8
const NOT_HERE = 16

const keyOf = (id: number, date: Day) => `${id}|${date}`
// kept while the app is open, so leaving the page does not lose a half-made plan
let draft: { pending: Pending; past: Pending[]; future: Pending[] } = { pending: new Map(), past: [], future: [] }

function useDraft() {
  const [state, set] = useState(draft)
  const put = (next: typeof draft) => {
    draft = next
    set(next)
  }
  useEffect(() => {
    const warn = (e: BeforeUnloadEvent) => draft.pending.size && e.preventDefault()
    window.addEventListener('beforeunload', warn)
    return () => window.removeEventListener('beforeunload', warn)
  }, [])
  return {
    pending: state.pending,
    change: (edit: (m: Map<string, RosterChange>) => void) => {
      const next = new Map(draft.pending)
      edit(next)
      put({ pending: next, past: [...draft.past.slice(-49), draft.pending], future: [] })
    },
    undo: state.past.length ? () => put({ pending: draft.past.at(-1)!, past: draft.past.slice(0, -1), future: [draft.pending, ...draft.future] }) : undefined,
    redo: state.future.length ? () => put({ pending: draft.future[0]!, past: [...draft.past, draft.pending], future: draft.future.slice(1) }) : undefined,
    reset: () => put({ pending: new Map(), past: [], future: [] }),
  }
}

/** What the rules say about a day when nothing is planned by hand. */
const usualOf = (row: RosterRow, c: number): Plan => ((row.flags[c]! & AUTO) || row.shifts[c] == null ? { kind: 'usual' } : { kind: 'shift', id: row.shifts[c]! })
const baseOf = (row: RosterRow, c: number): Plan => (row.flags[c]! & RULE_REST ? { kind: 'rest' } : usualOf(row, c))
const planOf = (m: { shiftId: number | null; isRest: boolean }): Plan => (m.isRest ? { kind: 'rest' } : m.shiftId == null ? { kind: 'usual' } : { kind: 'shift', id: m.shiftId })

const touch = matchMedia('(pointer: coarse)').matches

export default function Roster() {
  const me = useSession()
  const may = me.can('time.roster')
  const a = useAddress()
  const lists = useChoices()
  const filters = usePeopleFilters()
  const view = (['week', 'two', 'month'] as const).find((v) => v === a.get('view')) ?? 'week'
  const date = a.get('date') ?? today()
  const from = view === 'month' ? firstOf(monthOf(date)) : weekStart(date)
  const to = view === 'month' ? lastOf(monthOf(date)) : addDays(from, view === 'two' ? 13 : 6)
  const days = useMemo(() => eachDay(from, to), [from, to])
  const list = usePages<Paged>('time/roster', { from, to, ...filters }, 300)
  const rows = list.rows as RosterRow[] | undefined
  // the whole list is wanted: selections, totals and rotations speak about everybody shown
  useEffect(() => {
    if (!list.complete) list.more()
  })
  const { pending, change, undo, redo, reset } = useDraft()
  const [block, setBlock] = useState<Block | null>(null)
  const [dialog, setDialog] = useState<'rotate' | 'copy' | 'import' | null>(null)
  useEffect(() => setBlock(null), [from, to, list.total])

  const shifts = lists?.shifts ?? []
  const byId = useMemo(() => new Map((lists?.shifts ?? []).map((s) => [s.id, s])), [lists])
  const setMarks = useMemo(() => {
    const m = new Map<string, Plan>()
    for (const r of rows ?? []) for (const s of r.set) m.set(keyOf(r.employeeId, days[s.day]!), planOf(s))
    return m
  }, [rows, days])

  const read = useCallback(
    (row: RosterRow, c: number): { plan: Plan; by: 'rule' | 'roster' | 'new' } => {
      const key = keyOf(row.employeeId, days[c]!)
      const p = pending.get(key)
      if (p) return { plan: p.clear ? baseOf(row, c) : planOf(p), by: 'new' }
      const s = setMarks.get(key)
      return s ? { plan: s, by: 'roster' } : { plan: baseOf(row, c), by: 'rule' }
    },
    [pending, setMarks, days],
  )

  const names = useMemo(() => days.map((d) => showDay(d, 'full')), [days])
  const cell = useCallback(
    (row: RosterRow, c: number): GridCell | null => {
      const flags = row.flags[c]!
      if (flags & NOT_HERE) return { text: '', title: `${row.name} is not employed on ${showDay(days[c]!)}`, locked: true }
      const { plan, by } = read(row, c)
      const leave = row.leave.find((l) => l.day === c)
      const shift = plan.kind === 'shift' ? byId.get(plan.id) : undefined
      const text = plan.kind === 'rest' ? 'Off' : plan.kind === 'shift' ? (shift?.code ?? '?') : flags & AUTO ? 'Auto' : 'Flex'
      const says = plan.kind === 'rest' ? 'day off' : plan.kind === 'shift' ? `shift ${shift?.code ?? ''} ${shift?.name ?? ''}${shift?.timed ? `, ${hhmm(shift.startsAt)} to ${hhmm(shift.endsAt)}` : ''}` : flags & AUTO ? 'automatic, the first punch chooses the shift' : 'flexible hours'
      return {
        text: leave ? (
          <>
            {text}
            <small>{leave.code}</small>
          </>
        ) : (
          text
        ),
        tone: plan.kind === 'rest' ? 'away' : flags & HOLIDAY ? 'holiday' : by === 'rule' ? undefined : 'brand',
        quiet: by === 'rule',
        mark: by === 'new',
        locked: !!(flags & CLOSED),
        title: `${row.name}, ${names[c]}: ${says}${by === 'rule' ? ' (usual)' : by === 'new' ? ' (not saved yet)' : ' (planned)'}${flags & HOLIDAY ? ', holiday' : ''}${leave ? `, leave ${leave.code}` : ''}${flags & CLOSED ? ', closed month' : ''}`,
      }
    },
    [read, byId, names],
  )

  const sel = block && rows ? blockOf(block) : null
  const size = sel ? (sel.bottom - sel.top + 1) * (sel.right - sel.left + 1) : 0

  const apply = (wanted: Plan | 'clear') => {
    if (!sel || !rows || !may) return
    let locked = 0
    change((m) => {
      for (let r = sel.top; r <= sel.bottom; r++)
        for (let c = sel.left; c <= sel.right; c++) {
          const row = rows[r]
          if (!row) continue
          if (row.flags[c]! & (CLOSED | NOT_HERE)) {
            locked++
            continue
          }
          const date = days[c]!
          const key = keyOf(row.employeeId, date)
          const saved = setMarks.get(key)
          const plan = wanted === 'clear' ? null : wanted.kind === 'usual' ? usualOf(row, c) : wanted
          const base = baseOf(row, c)
          const same = (x: Plan | undefined | null, y: Plan) => !!x && x.kind === y.kind && (x.kind !== 'shift' || x.id === (y as { id: number }).id)
          // a day that ends up as its rule needs no entry of its own
          if (!plan || same(plan, base)) saved ? m.set(key, { employeeId: row.employeeId, date, shiftId: null, isRest: false, clear: true }) : m.delete(key)
          else if (same(saved, plan)) m.delete(key)
          else m.set(key, { employeeId: row.employeeId, date, shiftId: plan.kind === 'shift' ? plan.id : null, isRest: plan.kind === 'rest', clear: false })
        }
    })
    if (locked) toast.ok(`${locked === 1 ? '1 day' : `${locked} days`} left as they were: closed month or not employed`)
  }

  const save = useSend(() => call<RosterSaved>('POST', 'time/roster', { changes: [...pending.values()] }), {
    areas: ['time', 'tasks'],
    done: (r) => `Roster saved: ${daysWord(r.days)} of ${peopleWord(r.people)}${r.taskId ? '. Past days are being worked out again' : ''}`,
    after: reset,
  })

  /** A proposal speaks about whole periods of people, so it replaces what was pending there. */
  const take = (p: RosterProposal, people: readonly number[] | null, first?: Day, last?: Day) => {
    change((m) => {
      if (people && first && last) {
        const those = new Set(people)
        for (const [k, c] of m) if (those.has(c.employeeId) && c.date >= first && c.date <= last) m.delete(k)
      }
      for (const c of p.changes) m.set(keyOf(c.employeeId, c.date), c)
    })
    setDialog(null)
    toast.ok(p.changes.length ? `${count(p.changes.length)} days changed. Save to keep them` : 'The roster is already like this')
  }

  const inView = rows ? (sel ? rows.slice(sel.top, sel.bottom + 1) : rows) : []
  const ids = inView.map((r) => r.employeeId)

  /* how many people are planned per shift and day */
  const coverage = useMemo(() => {
    const per = new Map<string, number[]>()
    const add = (k: string, c: number) => {
      if (!per.has(k)) per.set(k, Array(days.length).fill(0))
      per.get(k)![c]!++
    }
    for (const r of rows ?? [])
      for (let c = 0; c < days.length; c++) {
        if (r.flags[c]! & NOT_HERE) continue
        const p = read(r, c).plan
        add(p.kind === 'rest' ? 'off' : r.leave.some((l) => l.day === c) ? 'leave' : p.kind === 'shift' ? String(p.id) : 'open', c)
      }
    const order = [...shifts.map((s) => String(s.id)), 'open', 'leave', 'off'].filter((k) => per.has(k))
    return order.map((k) => ({ label: k === 'off' ? 'Day off' : k === 'leave' ? 'On leave' : k === 'open' ? 'Automatic, flexible' : `Shift ${byId.get(Number(k))?.code ?? ''}`, cell: (c: number) => per.get(k)![c] || '' }))
  }, [rows, read, days, byId])

  /* somebody who works late and starts early the next morning */
  const tired = useMemo(() => {
    const out: { r: number; c: number; name: string; gap: number }[] = []
    rows?.forEach((row, r) => {
      for (let c = 0; c + 1 < days.length; c++) {
        const [x, y] = [read(row, c), read(row, c + 1)]
        if (x.by === 'rule' && y.by === 'rule') continue
        const [p, q] = [x.plan.kind === 'shift' ? byId.get(x.plan.id) : null, y.plan.kind === 'shift' ? byId.get(y.plan.id) : null]
        if (!p?.timed || !q?.timed) continue
        const gap = q.startsAt + 1440 - (p.endsAt <= p.startsAt ? p.endsAt + 1440 : p.endsAt)
        if (gap < 480) out.push({ r, c, name: row.name, gap })
      }
    })
    return out
  }, [rows, read, days, byId])

  const step = (n: number) => a.set({ date: view === 'month' ? firstOf(addMonths(monthOf(date), n)) : addDays(from, n * (view === 'two' ? 14 : 7)) })
  const keys = (e: React.KeyboardEvent) => {
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'z') {
      e.preventDefault()
      ;(e.shiftKey ? redo : undo)?.()
    } else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'y') {
      e.preventDefault()
      redo?.()
    } else if (e.key === 'Delete' || e.key === 'Backspace') apply('clear')
    else if (!e.ctrlKey && !e.metaKey && !e.altKey && e.key.length === 1) {
      const hit = shifts.find((s) => s.code.toLowerCase() === e.key.toLowerCase())
      if (hit) apply({ kind: 'shift', id: hit.id })
      else if (e.key === '-' || e.key === '0') apply({ kind: 'rest' })
    }
  }

  return (
    <Page
      wide
      title="Roster"
      lead={may ? 'Select days, then choose what they should be. Nothing changes until you save.' : 'Who works which shift, and who has a day off.'}
      actions={
        <>
          {may && (
            <Menu
              trigger={
                <Button icon="flow-arrow" iconEnd="caret-down">
                  Plan
                </Button>
              }
              items={[
                { label: 'Rotate shifts', icon: 'repeat', onSelect: () => setDialog('rotate') },
                { label: 'Copy a week', icon: 'copy', onSelect: () => (pending.size ? toast.error('Save or undo your changes first. Copying reads the saved roster.') : setDialog('copy')) },
                { separator: true },
                { label: 'Import from Excel', icon: 'file-arrow-up', onSelect: () => setDialog('import') },
              ]}
            />
          )}
          <Button icon="file-xls" href={url('time/roster/export', { from, to, ...filters })}>
            Excel
          </Button>
          {may && (
            <Button kind="primary" disabled={!pending.size} busy={save.isPending} onClick={() => save.mutate()}>
              {pending.size ? `Save ${daysWord(pending.size)}` : 'Save'}
            </Button>
          )}
        </>
      }
    >
      <div className="row between wrap">
        <div className="row wrap" style={{ gap: 10 }}>
          <Segmented
            label="Period"
            value={view}
            onChange={(v) => a.set({ view: v === 'week' ? null : v })}
            options={[
              { value: 'week', label: 'Week' },
              { value: 'two', label: '2 weeks' },
              { value: 'month', label: 'Month' },
            ]}
          />
          {view === 'month' ? (
            <MonthStepper value={monthOf(date)} max={addMonths(monthOf(today()), 24)} onChange={(m) => a.set({ date: firstOf(m) })} />
          ) : (
            <div className="stepper">
              <IconButton icon="caret-left" size="sm" label="Earlier" onClick={() => step(-1)} />
              <button type="button" className="stepper-now num" title="Go to this week" onClick={() => a.set({ date: null })}>
                {showRange(from, to)}
              </button>
              <IconButton icon="caret-right" size="sm" label="Later" onClick={() => step(1)} />
            </div>
          )}
        </div>
        <FilterBar />
      </div>

      {may && (
        <div className="time-palette" role="toolbar" aria-label="Set the selected days">
          <span className="time-palette-what sm">{sel ? (size === 1 ? `${rows![sel.top]?.name}, ${showDay(days[sel.left]!, 'short')}` : `${daysWord(size)} selected`) : touch ? 'Press a day, a name or a date' : 'Drag over days, or press a name or a date'}</span>
          {shifts.map((s) => (
            <button key={s.id} type="button" className="time-brush" disabled={!sel} title={`${s.name}${s.timed ? `, ${hhmm(s.startsAt)} to ${hhmm(s.endsAt)}` : ''}`} onClick={() => apply({ kind: 'shift', id: s.id })}>
              <b>{s.code}</b>
              <span>{s.name}</span>
            </button>
          ))}
          <button type="button" className="time-brush" disabled={!sel} title="A day off, whatever the usual weekly off is" onClick={() => apply({ kind: 'rest' })}>
            <b>Off</b>
            <span>Day off</span>
          </button>
          <button type="button" className="time-brush" disabled={!sel} title="Work with the usual shift, also on a weekly off" onClick={() => apply({ kind: 'usual' })}>
            <span>Usual shift</span>
          </button>
          <button type="button" className="time-brush" disabled={!sel} title="Take the plan away, so the rules of the person count again" onClick={() => apply('clear')}>
            <span>Clear plan</span>
          </button>
          <span className="grow" />
          <IconButton icon="arrow-counter-clockwise" size="sm" label="Undo" disabled={!undo} onClick={undo} />
          <IconButton icon="arrow-clockwise" size="sm" label="Redo" disabled={!redo} onClick={redo} />
          {!!pending.size && (
            <Button size="sm" kind="quiet" onClick={async () => (await confirm({ title: 'Discard all changes?', body: `${daysWord(pending.size)} go back to what is saved.`, action: 'Discard changes', danger: true })) && reset()}>
              Discard
            </Button>
          )}
        </div>
      )}
      {!!tired.length && (
        <Note
          tone="late"
          icon="moon-stars"
          action={
            <Popover trigger={<Button size="sm">Show</Button>} placement="bottom-end">
              {(close) => (
                <div className="menu" style={{ maxHeight: 320, overflow: 'auto' }}>
                  {tired.slice(0, 100).map((t) => (
                    <button
                      key={`${t.r}-${t.c}`}
                      type="button"
                      className="menu-item"
                      onClick={() => {
                        setBlock({ r0: t.r, c0: t.c, r1: t.r, c1: t.c + 1 })
                        close()
                      }}
                    >
                      {t.name}
                      <span className="end">
                        {showDay(days[t.c + 1]!, 'short')}, {Math.max(0, Math.round(t.gap / 60))} h
                      </span>
                    </button>
                  ))}
                </div>
              )}
            </Popover>
          }
        >
          {tired.length === 1 ? 'Once' : `${count(tired.length)} times`} somebody has less than 8 hours between two shifts.
        </Note>
      )}
      {list.error && !rows ? (
        <Note tone="absent">{list.error.message}</Note>
      ) : (
        <Grid
          label={`Roster ${showRange(from, to)}`}
          rows={rows}
          days={days}
          width={view === 'week' ? 76 : 46}
          cell={cell}
          block={block}
          onBlock={may ? setBlock : undefined}
          onKey={may ? keys : undefined}
          foot={coverage}
          onEnd={list.more}
          stale={list.stale}
          height="max(calc(100dvh - 370px), var(--time-list))"
          empty={
            <Empty icon="users-three" title="Nobody to plan">
              No person fits these filters.
            </Empty>
          }
        />
      )}
      <p className="sm faint">Grey days follow the usual shift and weekly off of the person, blue ones are planned here, a corner marks what is not saved yet.{may && ' Keys: the letter of a shift, 0 for a day off, Delete to clear, Ctrl+Z to undo.'}</p>

      {dialog === 'rotate' && <Rotate people={ids} all={!sel} shifts={shifts} from={sel ? days[sel.left]! : from} to={to} onClose={() => setDialog(null)} onTake={(p, f, t) => take(p, ids, f, t)} />}
      {dialog === 'copy' && <Copy people={ids} all={!sel} week={weekStart(from)} onClose={() => setDialog(null)} onTake={(p) => take(p, null)} />}
      {dialog === 'import' && <Import onClose={() => setDialog(null)} onTake={(p) => take(p, null)} exportUrl={url('time/roster/export', { from, to, ...filters })} />}
    </Page>
  )
}

/* ---------------------------------------------------------------------- dialogs */

const who = (n: number, all: boolean) => (all ? `Everybody shown, ${peopleWord(n)}` : `The ${peopleWord(n)} you selected`)

function Copy({ people, all, week, onClose, onTake }: { people: number[]; all: boolean; week: Day; onClose: () => void; onTake: (p: RosterProposal) => void }) {
  const [from, setFrom] = useState<Day | null>(week)
  const [weeks, setWeeks] = useState<number | null>(1)
  const start = from && weekStart(from)
  const send = useSend(() => call<RosterProposal>('POST', 'time/roster/copy', { people, week: start, weeks }), { after: onTake })
  return (
    <Dialog
      open
      onClose={onClose}
      title="Copy a week"
      sub={who(people.length, all)}
      onSubmit={() => start && weeks && send.mutate()}
      footer={
        <>
          <Button kind="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button kind="primary" submit busy={send.isPending} disabled={!start || !weeks || !people.length}>
            Copy into the roster
          </Button>
        </>
      }
    >
      <div className="fields">
        <DateField label="Week of" value={from} onChange={setFrom} hint={start ? showRange(start, addDays(start, 6)) : undefined} />
        <NumberField label="To how many weeks after it" value={weeks} onChange={setWeeks} error={fieldError(send.error, 'weeks')} hint={start && weeks ? `Until ${showDay(addDays(start, 7 * weeks + 6))}` : undefined} />
      </div>
    </Dialog>
  )
}

function Rotate({ people, all, shifts, from, to, onClose, onTake }: { people: number[]; all: boolean; shifts: ShiftChoice[]; from: Day; to: Day; onClose: () => void; onTake: (p: RosterProposal, from: Day, to: Day) => void }) {
  const patterns = useApi<RosterPattern[]>('time/roster/patterns')
  const [steps, setSteps] = useState<string[]>(shifts.filter((s) => s.timed).slice(0, 3).map((s) => String(s.id)))
  const [every, setEvery] = useState<number | null>(7)
  const [keep, setKeep] = useState(true)
  const [each, setEach] = useState(true)
  const [first, setFirst] = useState<Day | null>(from)
  const [last, setLast] = useState<Day | null>(daysBetween(from, to) < 27 ? addDays(from, 27) : to)
  const [name, setName] = useState('')
  const options = [...shifts.map((s) => ({ value: String(s.id), label: `${s.code}, ${s.name}`, hint: s.timed ? `${hhmm(s.startsAt)} to ${hhmm(s.endsAt)}` : undefined })), { value: 'off', label: 'Day off' }, { value: 'usual', label: 'Usual shift' }]
  const pattern = (n: string | null): RosterPattern => ({ name: n, everyDays: every ?? 7, keepRest: keep, steps: steps.map((s): PatternStep => ({ shiftId: s === 'off' || s === 'usual' ? null : Number(s), isRest: s === 'off' })) })
  const load = (p: RosterPattern) => {
    setSteps(p.steps.map((s) => (s.isRest ? 'off' : s.shiftId == null ? 'usual' : String(s.shiftId))))
    setEvery(p.everyDays)
    setKeep(p.keepRest)
    setName(p.name ?? '')
  }
  const send = useSend(() => call<RosterProposal>('POST', 'time/roster/rotate', { people, pattern: pattern(null), from: first, to: last, continueEach: each }), { after: (p) => onTake(p, first!, last!) })
  const store = useSend((l: RosterPattern[]) => call('PUT', 'time/roster/patterns', l), { areas: ['time'], done: 'Patterns saved' })
  const saved = patterns.data ?? []
  return (
    <Dialog
      open
      onClose={onClose}
      width={620}
      title="Rotate shifts"
      sub={who(people.length, all)}
      onSubmit={() => first && last && send.mutate()}
      footer={
        <>
          <Button kind="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button kind="primary" submit busy={send.isPending} disabled={!first || !last || !steps.length || !people.length}>
            Put into the roster
          </Button>
        </>
      }
    >
      <div className="stack">
        {!!saved.length && (
          <div className="row wrap" style={{ gap: 6 }}>
            <span className="sm muted">Saved patterns</span>
            {saved.map((p) => (
              <span key={p.name} className="time-saved">
                <button type="button" onClick={() => load(p)}>
                  {p.name}
                </button>
                <IconButton icon="x" size="sm" label={`Delete the pattern ${p.name}`} onClick={() => store.mutate(saved.filter((x) => x !== p))} />
              </span>
            ))}
          </div>
        )}
        <div className="stack" style={{ '--gap': '8px' } as React.CSSProperties}>
          <h3>One after the other</h3>
          {steps.map((s, i) => (
            <div key={i} className="row" style={{ gap: 8 }}>
              <span className="num faint" style={{ width: 18 }}>
                {i + 1}
              </span>
              <div className="grow">
                <SelectField aria-label={`Step ${i + 1}`} value={s} options={options} onChange={(v) => setSteps(steps.map((x, j) => (j === i ? v : x)))} />
              </div>
              <IconButton icon="arrow-up" size="sm" label="Move up" disabled={!i} onClick={() => setSteps(steps.map((x, j) => (j === i - 1 ? s : j === i ? steps[i - 1]! : x)))} />
              <IconButton icon="x" size="sm" label="Remove this step" disabled={steps.length === 1} onClick={() => setSteps(steps.filter((_, j) => j !== i))} />
            </div>
          ))}
          <div>
            <Button size="sm" kind="quiet" icon="plus" disabled={steps.length >= 31} onClick={() => setSteps([...steps, options[0]!.value])}>
              Add a step
            </Button>
          </div>
        </div>
        <div className="fields">
          <NumberField label="Change every" suffix="days" value={every} onChange={setEvery} error={fieldError(send.error, 'everyDays')} hint={every === 7 ? 'Every week' : undefined} />
          <span />
          <DateField label="From" value={first} onChange={setFirst} error={fieldError(send.error, 'from')} />
          <DateField label="Until" value={last} onChange={setLast} error={fieldError(send.error, 'to')} />
        </div>
        <Checkbox checked={keep} onChange={setKeep}>
          Keep weekly offs
        </Checkbox>
        <Switch checked={each} onChange={setEach} label="Everybody continues from the shift they have now" hint="Off: all of them start with step 1." />
        <div className="row" style={{ gap: 8, alignItems: 'flex-end' }}>
          <div className="grow">
            <TextField label="Save as a pattern" optional value={name} onChange={setName} placeholder="For example Three shifts, weekly" error={fieldError(store.error, 'name')} />
          </div>
          <Button busy={store.isPending} disabled={!name.trim()} onClick={() => store.mutate([...saved.filter((p) => p.name?.toLowerCase() !== name.trim().toLowerCase()), pattern(name.trim())])}>
            Save pattern
          </Button>
        </div>
      </div>
    </Dialog>
  )
}

function Import({ onClose, onTake, exportUrl }: { onClose: () => void; onTake: (p: RosterProposal) => void; exportUrl: string }) {
  const read = useSend((f: File) => {
    const body = new FormData()
    body.append('file', f)
    return call<RosterProposal>('POST', 'time/roster/import', body)
  })
  const p = read.data
  return (
    <Dialog
      open
      onClose={onClose}
      width={560}
      title="Import a roster"
      footer={
        <>
          <Button kind="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button kind="primary" disabled={!p?.changes.length} onClick={() => p && onTake(p)}>
            {p?.changes.length ? `Put ${daysWord(p.changes.length)} into the roster` : 'Put into the roster'}
          </Button>
        </>
      }
    >
      <div className="stack">
        <FileDrop accept=".xlsx" busy={read.isPending} title={p ? 'Choose another file' : 'Drop an Excel file here'} hint="Nothing is saved yet. You see the result in the grid first." onFile={(f) => read.mutate(f)} />
        {p ? (
          <>
            <Note tone={p.changes.length ? 'ok' : 'brand'}>
              {p.changes.length ? `${daysWord(p.changes.length)} of ${peopleWord(p.people)} will change.` : 'The file says the same as the roster, or nothing in it could be used.'}
              {p.skipped ? ` ${daysWord(p.skipped)} are left out: closed month or not employed.` : ''}
            </Note>
            {!!p.errors.length && (
              <div className="time-outcome-list" role="region" aria-label="Problems in the file" tabIndex={0}>
                <ul className="time-why">
                  {p.errors.map((e) => (
                    <li key={e}>{e}</li>
                  ))}
                </ul>
              </div>
            )}
          </>
        ) : (
          <div className="stack sm muted" style={{ '--gap': '6px' } as React.CSSProperties}>
            <p>
              Either a column for each date with the shift code in it, as in <a className="link" href={exportUrl}>the exported roster</a>, or one line per period with the columns Emp No, From, To and Shift.
            </p>
            <p>WO is a day off. AUTO or a dash goes back to the usual shift. An empty cell changes nothing.</p>
          </div>
        )}
      </div>
    </Dialog>
  )
}
