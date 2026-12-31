import { useMemo, useState } from 'react'
import type { CalendarRow, HolidayInput, HolidayRow, HolidaySuggestion, HolidayYear, SetupSaved } from '@/api/time'
import { call, fieldError, useApi, useSend } from '@/app/api'
import { type Day, daysBetween, eachDay, monthOf, showDay, showMonth, today } from '@/lib/dates'
import { Button, Checkbox, Combobox, DateField, Dialog, Empty, IconButton, Menu, Note, Page, Panel, SelectField, Skeleton, Table, Tabs, Tag, TextField, confirm, count, useUnsaved } from '@/ui'
import { days, peopleWord, RecalcDialog, type RecalcFor, useAddress } from './parts.tsx'

export default function Holidays() {
  const a = useAddress()
  const year = Number(a.get('year')) || Number(today().slice(0, 4))
  const tab = a.get('tab') === 'units' ? 'units' : 'list'
  const only = Number(a.get('calendar')) || null
  const { data, error } = useApi<HolidayYear>('time/holidays', { year })
  const [edit, setEdit] = useState<HolidayRow | 'new' | null>(null)
  const [calendar, setCalendar] = useState<CalendarRow | 'new' | null>(null)
  const [many, setMany] = useState<'copy' | 'suggest' | null>(null)
  const [recalc, setRecalc] = useState<RecalcFor | null>(null)
  const active = data?.calendars.filter((c) => !c.archived) ?? []
  const shown = data?.holidays.filter((h) => !only || h.calendarIds.includes(only)) ?? []
  const changed = (dates: Day[], calendars: number[], what: string) => {
    const past = dates.filter((d) => d <= today()).sort()[0]
    if (past) setRecalc({ from: past, calendarIds: [...new Set(calendars)], what })
  }
  const months = [...new Set(shown.map((h) => monthOf(h.date)))]
  return (
    <Page
      title="Holidays"
      lead="Paid days without work. Each unit follows one calendar; a person can have another one."
      actions={
        <>
          <div className="stepper">
            <IconButton icon="caret-left" size="sm" label="Year before" onClick={() => a.set({ year: year - 1 })} />
            <span className="stepper-now time-year-now num">{year}</span>
            <IconButton icon="caret-right" size="sm" label="Year after" onClick={() => a.set({ year: year + 1 })} />
          </div>
          <Menu
            trigger={
              <Button iconEnd="caret-down" disabled={!active.length}>
                Fill the year
              </Button>
            }
            items={[
              { label: `Copy from ${year - 1}`, icon: 'copy', onSelect: () => setMany('copy') },
              { label: 'Suggest Indian holidays', icon: 'calendar-star', onSelect: () => setMany('suggest') },
            ]}
          />
          <Button kind="primary" icon="plus" disabled={!active.length} onClick={() => setEdit('new')}>
            Add a holiday
          </Button>
        </>
      }
    >
      <Tabs
        label="Holidays"
        value={tab}
        onChange={(t) => a.set({ tab: t === 'list' ? null : t })}
        tabs={[
          { value: 'list', label: 'Holidays', icon: 'calendar-star', count: data?.holidays.length },
          { value: 'units', label: 'Calendars and units', icon: 'tree-structure' },
        ]}
      />
      {error ? (
        <Note tone="absent">{error.message}</Note>
      ) : !data ? (
        <Skeleton h={320} r={12} />
      ) : tab === 'list' ? (
        <>
          {data.peopleWithout > 0 && (
            <Note tone="late" action={<Button size="sm" onClick={() => a.set({ tab: 'units' })}>Assign calendars</Button>}>
              {peopleWord(data.peopleWithout)} {data.peopleWithout === 1 ? 'has' : 'have'} no holidays, because their unit follows no calendar.
            </Note>
          )}
          {active.length > 1 && (
            <div className="time-states time-small" role="group" aria-label="Calendar">
              <button type="button" aria-pressed={!only} onClick={() => a.set({ calendar: null })}>
                <span>All calendars</span>
              </button>
              {active.map((c) => (
                <button key={c.id} type="button" aria-pressed={only === c.id} onClick={() => a.set({ calendar: only === c.id ? null : c.id })}>
                  <b className="num">{c.holidays}</b>
                  <span>{c.name}</span>
                </button>
              ))}
            </div>
          )}
          {!active.length ? (
            <Empty icon="calendar-star" title="Make a calendar first" action={<Button kind="primary" onClick={() => setCalendar('new')}>Add a calendar</Button>}>
              A calendar holds the holidays of one place or company. Units then follow it.
            </Empty>
          ) : !shown.length ? (
            <Empty
              icon="calendar-star"
              title={`No holidays in ${year} yet`}
              action={
                <div className="row" style={{ gap: 8 }}>
                  <Button onClick={() => setMany('copy')}>Copy from {year - 1}</Button>
                  <Button onClick={() => setMany('suggest')}>Suggest Indian holidays</Button>
                </div>
              }
            >
              Start from last year or from a list of common holidays, and change what is different.
            </Empty>
          ) : (
            <Panel flush>
              {months.map((m) => (
                <section key={m} className="time-holiday-month">
                  <h3>{showMonth(m).split(' ')[0]}</h3>
                  <ul>
                    {shown
                      .filter((h) => monthOf(h.date) === m)
                      .map((h) => (
                        <li key={h.id}>
                          <button type="button" className="time-holiday" onClick={() => setEdit(h)}>
                            <span className="time-holiday-date">
                              <b className="num">{Number(h.date.slice(8))}</b>
                              <span className="sm faint">{showDay(h.date, 'weekday')}</span>
                            </span>
                            <span className="grow">{h.name}</span>
                            {active.length > 1 && (
                              <span className="row wrap time-holiday-in">
                                {h.calendarIds.length === active.length ? <Tag>All calendars</Tag> : h.calendarIds.map((c) => <Tag key={c}>{data.calendars.find((x) => x.id === c)?.name}</Tag>)}
                              </span>
                            )}
                          </button>
                        </li>
                      ))}
                  </ul>
                </section>
              ))}
            </Panel>
          )}
        </>
      ) : (
        <CalendarsAndUnits data={data} onEdit={setCalendar} onChanged={setRecalc} />
      )}
      {edit && data && <HolidayForm year={year} holiday={edit === 'new' ? null : edit} calendars={active} preset={only} onClose={() => setEdit(null)} onChanged={changed} />}
      {calendar && data && <CalendarForm calendar={calendar === 'new' ? null : calendar} others={active} data={data} onClose={() => setCalendar(null)} onChanged={setRecalc} />}
      {many && data && <Many how={many} year={year} data={data} calendars={active} onClose={() => setMany(null)} onChanged={changed} />}
      {recalc && <RecalcDialog about={recalc} onClose={() => setRecalc(null)} />}
    </Page>
  )
}

function HolidayForm({ holiday, year, calendars, preset, onClose, onChanged }: { holiday: HolidayRow | null; year: number; calendars: CalendarRow[]; preset: number | null; onClose: () => void; onChanged: (d: Day[], c: number[], what: string) => void }) {
  const [name, setName] = useState(holiday?.name ?? '')
  const [date, setDate] = useState<Day | null>(holiday?.date ?? null)
  const [until, setUntil] = useState<Day | null>(null)
  const [ids, setIds] = useState<number[]>(holiday?.calendarIds ?? (preset ? [preset] : calendars.map((c) => c.id)))
  const body: HolidayInput = { name, date, calendarIds: ids }
  // a festival of several days is one holiday for each of them, so that a single day can be changed later
  const last = date && until && until > date ? until : date
  const length = date && last ? daysBetween(date, last) + 1 : 1
  const list = date && last ? eachDay(date, last).map((d) => ({ ...body, date: d })) : [body]
  const after = (r: SetupSaved) => {
    onClose()
    if (r.recalculate) onChanged([date, holiday?.date].filter((d): d is Day => !!d), [...ids, ...(holiday?.calendarIds ?? [])], `${name || holiday?.name} has changed.`)
  }
  const save = useSend(() => (holiday ? call<SetupSaved>('PUT', `time/holidays/${holiday.id}`, body) : call<SetupSaved>('POST', 'time/holidays', list)), { areas: ['time'], done: length > 1 ? `${length} holidays saved` : 'Holiday saved', after })
  const drop = useSend(() => call<SetupSaved>('DELETE', `time/holidays/${holiday!.id}`), { areas: ['time'], done: 'Holiday deleted', after })
  return (
    <Dialog
      open
      title={holiday ? holiday.name : 'New holiday'}
      onClose={onClose}
      onSubmit={() => save.mutate()}
      footer={
        <>
          {holiday && (
            <Button kind="danger-quiet" busy={drop.isPending} onClick={async () => (await confirm({ title: `Delete ${holiday.name}?`, body: `${showDay(holiday.date, 'full')} becomes a normal day again.`, action: 'Delete holiday', danger: true })) && drop.mutate()}>
              Delete
            </Button>
          )}
          <span className="grow" />
          <Button kind="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button kind="primary" submit busy={save.isPending} disabled={length > 31}>
            {length > 1 ? `Save ${length} days` : 'Save holiday'}
          </Button>
        </>
      }
    >
      <div className="stack">
        <TextField label="Name" value={name} onChange={setName} maxLength={120} autoFocus={!holiday} error={fieldError(save.error, 'name')} />
        {holiday ? (
          <DateField label="Date" value={date} onChange={setDate} error={fieldError(save.error, 'date')} hint={date ? showDay(date, 'full') : undefined} />
        ) : (
          <div className="fields">
            <DateField label="Date" value={date} onChange={setDate} min={`${year - 1}-01-01`} error={fieldError(save.error, 'date')} hint={date ? showDay(date, 'full') : undefined} />
            <DateField label="Last day" optional value={until} onChange={setUntil} min={date ?? undefined} error={length > 31 ? 'Choose at most 31 days.' : undefined} hint={length > 1 ? `${length} days in a row` : 'For a festival of several days'} />
          </div>
        )}
        {calendars.length > 1 && (
          <fieldset className="time-checks">
            <legend>In these calendars</legend>
            {calendars.map((c) => (
              <Checkbox key={c.id} checked={ids.includes(c.id)} onChange={(on) => setIds(on ? [...ids, c.id] : ids.filter((x) => x !== c.id))}>
                {c.name} <span className="faint">{peopleWord(c.people)}</span>
              </Checkbox>
            ))}
          </fieldset>
        )}
        {fieldError(save.error, 'calendarIds') && <Note tone="absent">{fieldError(save.error, 'calendarIds')}</Note>}
      </div>
    </Dialog>
  )
}

type Line = { on: boolean; name: string; date: Day | null; ids: number[]; moves: boolean }

/** A list to go through before anything is added: from last year, or from common Indian holidays. */
function Many({ how, year, data, calendars, onClose, onChanged }: { how: 'copy' | 'suggest'; year: number; data: HolidayYear; calendars: CalendarRow[]; onClose: () => void; onChanged: (d: Day[], c: number[], what: string) => void }) {
  const last = useApi<HolidayYear>(how === 'copy' ? 'time/holidays' : null, { year: year - 1 }, { keep: false })
  const common = useApi<HolidaySuggestion[]>('time/holidays/suggestions', { year }, { keep: false })
  const [all, setAll] = useState<number[]>(calendars.map((c) => c.id))
  const start = useMemo<Line[] | null>(() => {
    if (!common.data || (how === 'copy' && !last.data)) return null
    const taken = new Set(data.holidays.map((h) => h.date))
    if (how === 'suggest') return common.data.map((s) => ({ on: s.fixed && !!s.date && !taken.has(s.date), name: s.name, date: s.date, ids: [], moves: !s.fixed }))
    return last.data!.holidays.map((h) => {
      // a festival that follows the moon gets the date of the new year when it is known
      const known = common.data.find((s) => s.name.toLowerCase() === h.name.toLowerCase())
      const same = h.date.slice(5) === '02-29' ? null : `${year}${h.date.slice(4)}`
      const date = known && !known.fixed ? known.date : same
      return { on: !!date && !taken.has(date), name: h.name, date, ids: h.calendarIds.filter((c) => calendars.some((x) => x.id === c)), moves: !!known && !known.fixed }
    })
  }, [common.data, last.data])
  const [edited, setEdited] = useState<Line[] | null>(null)
  const lines = edited ?? start
  const set = (i: number, x: Partial<Line>) => setEdited(lines!.map((l, j) => (j === i ? { ...l, ...x } : l)))
  const chosen = lines?.filter((l) => l.on) ?? []
  const calendarsOf = (l: Line) => (how === 'copy' ? (l.ids.length ? l.ids : all) : all)
  const save = useSend(() => call<SetupSaved>('POST', 'time/holidays', chosen.map((l) => ({ name: l.name, date: l.date, calendarIds: calendarsOf(l) }))), {
    areas: ['time'],
    done: chosen.length === 1 ? '1 holiday added' : `${chosen.length} holidays added`,
    after: () => {
      onClose()
      onChanged(chosen.map((l) => l.date!), chosen.flatMap(calendarsOf), 'Holidays were added to days that have passed.')
    },
  })
  return (
    <Dialog
      open
      width={680}
      title={how === 'copy' ? `Copy holidays from ${year - 1}` : `Common Indian holidays in ${year}`}
      sub={how === 'copy' ? 'Festivals that follow the moon fall on another date each year. Check every line.' : 'A starting point, not an official list. Check it against the notice of your state or company.'}
      onClose={onClose}
      dirty={!!edited}
      onSubmit={() => save.mutate()}
      footer={
        lines && !lines.length ? (
          <Button onClick={onClose}>Close</Button>
        ) : (
        <>
          <Button kind="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button kind="primary" submit busy={save.isPending} disabled={!chosen.length || chosen.some((l) => !l.date || !l.name.trim())}>
            {!chosen.length ? 'Add holidays' : chosen.length === 1 ? 'Add 1 holiday' : `Add ${chosen.length} holidays`}
          </Button>
        </>
        )
      }
    >
      <div className="stack">
        {how === 'suggest' && calendars.length > 1 && <Combobox label="Add to" multiple allLabel="Choose calendars" noun="calendars" options={calendars.map((c) => ({ value: c.id, label: c.name }))} value={all} onChange={setAll} error={fieldError(save.error, 'calendarIds')} />}
        {save.error?.field && save.error.field !== 'calendarIds' && <Note tone="absent">{save.error.message}</Note>}
        {!lines ? (
          <Skeleton h={260} />
        ) : !lines.length ? (
          <Empty icon="calendar-blank" title={`There are no holidays in ${year - 1}`}>
            Nothing can be copied.
          </Empty>
        ) : (
          <ul className="time-many">
            {lines.map((l, i) => (
              <li key={i} data-off={!l.on || undefined}>
                <Checkbox aria-label={`Add ${l.name}`} checked={l.on} onChange={(on) => set(i, { on })} />
                <span className="grow">
                  <TextField size="sm" aria-label="Name" value={l.name} onChange={(name) => set(i, { name })} />
                </span>
                <span style={{ width: 170 }}>
                  <DateField size="sm" aria-label={`Date of ${l.name}`} value={l.date} onChange={(date) => set(i, { date, on: !!date || l.on })} />
                </span>
                <span className="time-many-hint sm faint">
                  {data.holidays.some((h) => h.date === l.date) ? 'This day is already a holiday' : l.moves ? (l.date ? 'Moves every year, check the date' : 'Moves every year, enter the date') : l.date ? showDay(l.date, 'weekday') : ''}
                </span>
              </li>
            ))}
          </ul>
        )}
      </div>
    </Dialog>
  )
}

function CalendarForm({ calendar, others, data, onClose, onChanged }: { calendar: CalendarRow | null; others: CalendarRow[]; data: HolidayYear; onClose: () => void; onChanged: (r: RecalcFor) => void }) {
  const [name, setName] = useState(calendar?.name ?? '')
  const [archive, setArchive] = useState(false)
  const [other, setOther] = useState<number | null>(null)
  const used = !!calendar && (calendar.people > 0 || calendar.own > 0 || data.units.some((u) => u.calendarId === calendar.id))
  const save = useSend((archived: boolean) => call<SetupSaved>(calendar ? 'PUT' : 'POST', calendar ? `time/calendars/${calendar.id}` : 'time/calendars', { name, archived, replaceWith: other }), {
    areas: ['time', 'choices'],
    done: 'Calendar saved',
    after: (r) => {
      onClose()
      if (r.recalculate && other) onChanged({ calendarIds: [other], what: 'People now follow another calendar.' })
    },
  })
  return (
    <Dialog
      open
      title={calendar ? calendar.name : 'New calendar'}
      onClose={onClose}
      onSubmit={() => save.mutate(archive || !!calendar?.archived)}
      footer={
        <>
          {calendar &&
            (calendar.archived ? (
              <Button kind="quiet" onClick={() => save.mutate(false)}>
                Bring back
              </Button>
            ) : (
              !archive && (
                <Button kind="quiet" onClick={() => (used ? setArchive(true) : save.mutate(true))}>
                  Archive
                </Button>
              )
            ))}
          <span className="grow" />
          <Button kind="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button kind="primary" submit busy={save.isPending} disabled={archive && !other}>
            {archive ? 'Archive calendar' : 'Save calendar'}
          </Button>
        </>
      }
    >
      <div className="stack">
        <TextField label="Name" value={name} onChange={setName} maxLength={100} autoFocus error={fieldError(save.error, 'name')} hint="For example the state or the plant" />
        {archive && <SelectField label="Units and people follow instead" value={other == null ? '' : String(other)} placeholder="Choose a calendar" options={others.filter((c) => c.id !== calendar?.id).map((c) => ({ value: String(c.id), label: c.name }))} onChange={(v) => setOther(Number(v))} error={fieldError(save.error, 'replaceWith')} />}
      </div>
    </Dialog>
  )
}

function CalendarsAndUnits({ data, onEdit, onChanged }: { data: HolidayYear; onEdit: (c: CalendarRow | 'new') => void; onChanged: (r: RecalcFor) => void }) {
  const [set, setSet] = useState<Record<number, number | null>>({})
  const changes = data.units.filter((u) => u.id in set && set[u.id] !== u.calendarId)
  useUnsaved(changes.length > 0)
  const active = data.calendars.filter((c) => !c.archived)
  const save = useSend(() => call<SetupSaved>('PUT', 'time/calendars/units', changes.map((u) => ({ unitId: u.id, calendarId: set[u.id] }))), {
    areas: ['time'],
    done: 'Calendars assigned',
    after: (r) => {
      setSet({})
      if (r.recalculate) onChanged({ unitIds: changes.map((u) => u.id), from: `${data.year}-01-01`, what: 'Units now follow another calendar.' })
    },
  })
  return (
    <div className="stack" style={{ '--gap': '20px' } as React.CSSProperties}>
      <Panel
        flush
        title="Calendars"
        actions={
          <Button size="sm" icon="plus" onClick={() => onEdit('new')}>
            Add a calendar
          </Button>
        }
      >
        <Table
          rows={data.calendars}
          rowKey={(c) => c.id}
          onRow={onEdit}
          columns={[
            { key: 'name', head: 'Name', phone: 'title', cell: (c) => <>{c.name} {c.archived && <Tag>Archived</Tag>}</> },
            { key: 'n', head: `Holidays in ${data.year}`, align: 'right', cell: (c) => days(c.holidays) },
            { key: 'people', head: 'People', align: 'right', cell: (c) => count(c.people) },
            { key: 'own', head: 'Chosen for the person', align: 'right', cell: (c) => count(c.own) },
          ]}
          empty={
            <Empty icon="calendar-star" title="No calendars yet">
              Add one for each place that has its own holidays.
            </Empty>
          }
        />
      </Panel>
      <Panel
        flush
        title="Units"
        sub="A person without a calendar of their own follows the one of their unit."
        foot={
          !!changes.length && (
            <div className="row" style={{ gap: 8, justifyContent: 'flex-end' }}>
              <Button kind="quiet" onClick={() => setSet({})}>
                Undo
              </Button>
              <Button kind="primary" busy={save.isPending} onClick={() => save.mutate()}>
                {changes.length === 1 ? 'Save 1 unit' : `Save ${changes.length} units`}
              </Button>
            </div>
          )
        }
      >
        <Table
          rows={data.units}
          rowKey={(u) => u.id}
          columns={[
            { key: 'unit', head: 'Unit', phone: 'title', cell: (u) => <>{u.name} <span className="faint sm">{u.type}</span></> },
            { key: 'people', head: 'People', align: 'right', width: 100, cell: (u) => count(u.people) },
            {
              key: 'calendar',
              head: 'Calendar',
              width: 300,
              cell: (u) => <SelectField size="sm" aria-label={`Calendar of ${u.name}`} value={String((u.id in set ? set[u.id] : u.calendarId) ?? 0)} options={[{ value: '0', label: 'No holidays' }, ...active.map((c) => ({ value: String(c.id), label: c.name }))]} onChange={(v) => setSet({ ...set, [u.id]: Number(v) || null })} />,
            },
          ]}
        />
      </Panel>
    </div>
  )
}
