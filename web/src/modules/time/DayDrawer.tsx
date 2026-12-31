import { type ReactNode, useEffect, useMemo, useState } from 'react'
import { Link } from 'react-router'
import type { CorrectionInput, CorrectionResult, CorrectionRow, DayDetail, DayFigures, PunchChange, PunchRow } from '@/api/time'
import { call, fieldError, file, useApi, useSend } from '@/app/api'
import { useSession } from '@/app/session'
import { type Day, addDays, daysBetween, monthOf, showDay, today } from '@/lib/dates'
import { Avatar, Button, DayStrip, Drawer, Dialog, Empty, Icon, IconButton, Menu, Note, Pill, Skeleton, Tag, hhmm } from '@/ui'
import { Clock, hours, lineOf, minutesOf, momentOf, PunchTime, rangeOf, ReasonField, span, stateOf, symbolInfo, usePreview, when } from './parts.tsx'

type Edit = { kind: 'add'; key: number; at: number | null } | { kind: 'move'; id: number; at: number | null } | { kind: 'remove'; id: number } | { kind: 'back'; id: number }

/** One day of one person: what happened, why it counts as it does, and the place to correct it. */
export function DayDrawer({ id, date, onDate, onClose }: { id: number; date: Day; onDate?: (d: Day) => void; onClose: () => void }) {
  const me = useSession()
  const { data, error, isPlaceholderData } = useApi<DayDetail>(`time/people/${id}/days/${date}`)
  const [edits, setEdits] = useState<Edit[]>([])
  const [reason, setReason] = useState('')
  const [photo, setPhoto] = useState<PunchRow | null>(null)
  useEffect(() => {
    setEdits([])
    setReason('')
  }, [id, date])

  const changes = useMemo<PunchChange[]>(
    () =>
      edits.flatMap((e): PunchChange[] =>
        e.kind === 'add'
          ? e.at == null
            ? []
            : [{ action: 'Add', punchId: null, at: momentOf(date, e.at) }]
          : e.kind === 'move'
            ? e.at == null
              ? []
              : [{ action: 'Move', punchId: e.id, at: momentOf(date, e.at) }]
            : [{ action: e.kind === 'remove' ? 'Remove' : 'PutBack', punchId: e.id, at: null }],
      ),
    [edits, date],
  )
  const body: CorrectionInput | null = changes.length ? { employeeId: id, date, changes, reason: null, preview: true } : null
  const preview = usePreview<CorrectionResult>('time/corrections', body)
  const save = useSend(() => call<CorrectionResult>('POST', 'time/corrections', { ...body, reason, preview: false }), {
    areas: ['time'],
    done: 'Day corrected',
    after: () => {
      setEdits([])
      setReason('')
    },
  })

  const may = me.can('time.correct') && !!data && !data.closed && date <= today()
  const day = data?.day
  const night = !!data?.shift && data.shift.startsAt > 0 && data.shift.endsAt <= data.shift.startsAt
  const line = day && lineOf(day)
  const state = day && stateOf(day)
  const without = (id: number) => edits.filter((e) => e.kind === 'add' || e.id !== id)
  const editOf = (id: number) => edits.find((e) => e.kind !== 'add' && e.id === id)

  return (
    <Drawer
      open
      onClose={onClose}
      width={620}
      dirty={!!edits.length}
      lead={data && <Avatar name={data.person.name} src={file(data.person.photoId)} size={44} />}
      title={data ? data.person.name : 'Attendance'}
      sub={data && [data.person.empNo, data.person.unit, data.person.department].filter(Boolean).join(' · ')}
      footer={
        edits.length ? (
          <>
            <Button kind="quiet" onClick={() => setEdits([])}>
              Undo changes
            </Button>
            <Button kind="primary" busy={save.isPending} disabled={!changes.length || !!preview.error} onClick={() => save.mutate()}>
              Save correction
            </Button>
          </>
        ) : undefined
      }
    >
      <div className="stack" style={{ '--gap': '18px' } as React.CSSProperties}>
        <div className="row between wrap">
          <div className="row" style={{ gap: 4 }}>
            {onDate && <IconButton icon="caret-left" size="sm" label="Day before" disabled={!!edits.length} onClick={() => onDate(addDays(date, -1))} />}
            <b>{showDay(date, 'full')}</b>
            {onDate && <IconButton icon="caret-right" size="sm" label="Day after" disabled={date >= today() || !!edits.length} onClick={() => onDate(addDays(date, 1))} />}
          </div>
          <Link className="link sm" to={`/time/person/${id}?month=${monthOf(date)}`}>
            Whole month
          </Link>
        </div>
        {error && <Note tone="absent">{error.message}</Note>}
        {!data && !error && <Skeleton h={220} r={10} />}
        {data && (
          <div className={isPlaceholderData ? 'stack stale' : 'stack'} style={{ '--gap': '18px' } as React.CSSProperties}>
            {data.closed && (
              <Note icon="lock-key">
                {showDay(date, 'normal')} is in a closed month, so this day cannot be changed.
              </Note>
            )}
            {day && line && state ? (
              <>
                <div className="stack" style={{ '--gap': '12px' } as React.CSSProperties}>
                  <div className="row wrap" style={{ gap: 8 }}>
                    <Pill tone={state.tone}>{state.text}</Pill>
                    {day.shift && <Tag>Shift {day.shift}</Tag>}
                    {day.corrected && (
                      <Pill tone="brand" icon="pencil-simple">
                        Corrected
                      </Pill>
                    )}
                    {day.excused && <Pill>Late or early excused</Pill>}
                    {data.holiday && <Pill tone="holiday">{data.holiday}</Pill>}
                  </div>
                  <DayStrip {...rangeOf([day])} shift={line.shift} spans={line.spans} punches={line.punches} now={line.now} />
                </div>
                <dl className="time-figures">
                  <Figure name="Worked" value={hours(day.workMinutes)} />
                  <Figure name="Late" value={day.lateMinutes ? span(day.lateMinutes) : '–'} />
                  <Figure name="Early" value={day.earlyMinutes ? span(day.earlyMinutes) : '–'} />
                  <Figure name="Overtime" value={day.overtimeMinutes ? hours(day.overtimeMinutes) : '–'} />
                  <Figure name="Paid" value={`${day.pay} ${day.pay === 1 ? 'day' : 'days'}`} />
                </dl>
              </>
            ) : (
              <Empty icon="calendar-x" title="Nothing was worked out for this day">
                The person was not employed here yet, or the day has not come.
              </Empty>
            )}

            <section className="stack" style={{ '--gap': '8px' } as React.CSSProperties}>
              <div className="row between">
                <h3>Punches</h3>
                {may && (
                  <Button size="sm" kind="tint" icon="plus" onClick={() => setEdits([...edits, { kind: 'add', key: Date.now(), at: null }])}>
                    Add a punch
                  </Button>
                )}
              </div>
              {!data.punches.length && !edits.length && <p className="muted">{date === today() ? 'No punch yet today.' : 'No punch on this day.'}</p>}
              <ul className="time-punches">
                {data.punches.map((p) => {
                  const e = editOf(p.id)
                  return (
                    <li key={p.id} data-off={(p.state !== 'Counted' && e?.kind !== 'back') || e?.kind === 'remove' || e?.kind === 'move' || undefined} data-edited={!!e || undefined}>
                      <PunchLine punch={p} day={date} onPhoto={() => setPhoto(p)} note={e?.kind === 'remove' ? 'Will be removed' : e?.kind === 'back' ? 'Will count again' : null} />
                      {e ? (
                        <IconButton icon="arrow-counter-clockwise" size="sm" label="Undo this change" onClick={() => setEdits(without(p.id))} />
                      ) : (
                        may &&
                        (p.state === 'Counted' ? (
                          <Menu
                            trigger={<IconButton icon="dots-three" size="sm" label={`Change the punch at ${p.at.slice(11, 16)}`} />}
                            items={[
                              { label: 'Move to another time', icon: 'clock', onSelect: () => setEdits([...without(p.id), { kind: 'move', id: p.id, at: minutesOf(date, p.at) }]) },
                              { label: 'Remove', icon: 'x-circle', danger: true, onSelect: () => setEdits([...without(p.id), { kind: 'remove', id: p.id }]) },
                            ]}
                          />
                        ) : (
                          <Button size="sm" kind="quiet" onClick={() => setEdits([...without(p.id), { kind: 'back', id: p.id }])}>
                            {p.state === 'Waiting' ? 'Count it' : 'Put back'}
                          </Button>
                        ))
                      )}
                      {e?.kind === 'move' && (
                        <div className="time-punch-edit">
                          <PunchTime label="Move to" value={e.at} night={night} autoFocus onChange={(at) => setEdits(edits.map((x) => (x === e ? { ...e, at } : x)))} />
                        </div>
                      )}
                    </li>
                  )
                })}
                {edits.map((e) =>
                  e.kind === 'add' ? (
                    <li key={e.key} data-edited>
                      <div className="time-punch-edit grow">
                        <PunchTime label="New punch at" value={e.at} night={night} autoFocus onChange={(at) => setEdits(edits.map((x) => (x === e ? { ...e, at } : x)))} />
                      </div>
                      <IconButton icon="x" size="sm" label="Do not add it" onClick={() => setEdits(edits.filter((x) => x !== e))} />
                    </li>
                  ) : null,
                )}
              </ul>
            </section>

            {!!edits.length && (
              <section className="stack time-change-box" aria-live="polite">
                <h3>What it changes</h3>
                {preview.error ? <Note tone="absent">{preview.error.message}</Note> : preview.last ? <Outcome result={preview.last} date={date} busy={preview.busy} /> : <p className="muted">{changes.length ? 'Working it out' : 'Enter a time to see the result.'}</p>}
                <ReasonField value={reason} onChange={setReason} error={fieldError(save.error, 'reason')} />
                {save.error?.field && save.error.field !== 'reason' && <Note tone="absent">{save.error.message}</Note>}
              </section>
            )}

            {!edits.length && day && <Why data={data} />}
            {!edits.length && !!data.corrections.length && (
              <section className="stack" style={{ '--gap': '8px' } as React.CSSProperties}>
                <h3>Corrections</h3>
                <CorrectionList rows={data.corrections} />
              </section>
            )}
          </div>
        )}
      </div>
      {photo && (
        <Dialog open onClose={() => setPhoto(null)} title={`${photo.at.slice(11, 19)}, ${photo.terminal ?? sourceName(photo)}`} sub={showDay(photo.at.slice(0, 10), 'full')} width={440}>
          <img src={file(photo.photoId)!} alt={`Taken at the punch at ${photo.at.slice(11, 16)}`} style={{ width: '100%', borderRadius: 10 }} />
        </Dialog>
      )}
    </Drawer>
  )
}

const Figure = ({ name, value }: { name: string; value: ReactNode }) => (
  <div>
    <dt>{name}</dt>
    <dd className="num">{value}</dd>
  </div>
)

const sourceName = (p: PunchRow) => ({ Terminal: 'Terminal', Kiosk: 'FaceMarq terminal', Phone: 'Phone', Manual: 'Added by hand', Import: 'Imported' })[p.source]
const STATES = { Counted: null, Removed: 'Removed', Waiting: 'Waiting for approval', Refused: 'Refused' } as const
const VERIFIED = { Unknown: null, Face: 'by face', Card: 'by card', Finger: 'by finger', Pin: 'by PIN' } as const

function PunchLine({ punch: p, day, onPhoto, note }: { punch: PunchRow; day: Day; onPhoto: () => void; note: string | null }) {
  const off = p.movedTo ? `Moved to ${p.movedTo.slice(11, 16)}` : STATES[p.state]
  return (
    <>
      {p.photoId ? (
        <button type="button" className="time-punch-photo" aria-label="Show the picture" onClick={onPhoto}>
          <img src={file(p.photoId)!} alt="" loading="lazy" />
        </button>
      ) : (
        <span className="time-punch-photo">
          <Icon name={p.source === 'Manual' ? 'pencil-simple' : p.source === 'Phone' ? 'device-mobile' : 'device-tablet'} size={18} />
        </span>
      )}
      <span className="time-punch-main">
        <span className="row" style={{ gap: 8 }}>
          <b className="num time-punch-at">
            <Clock day={day} at={p.at} />
          </b>
          {p.state === 'Counted' && p.direction !== 'None' && <span className="muted">{p.direction}</span>}
          {(note ?? off) && <Tag>{note ?? off}</Tag>}
        </span>
        <span className="sm faint">
          {[p.terminal ?? sourceName(p), VERIFIED[p.verified], p.by && `by ${p.by}`, p.source === 'Manual' && p.note].filter(Boolean).join(', ')}
        </span>
      </span>
    </>
  )
}

/** The day before and after a change, side by side. Only what differs is strong. */
function Outcome({ result, date, busy }: { result: CorrectionResult; date: Day; busy: boolean }) {
  const show = (f: DayFigures | null): [string, string][] => [
    ['Result', f ? symbolInfo(f.symbol).name : 'No day'],
    ['In', f?.firstIn ? f.firstIn.slice(11, 16) : '–'],
    ['Last punch', f?.lastPunch ? f.lastPunch.slice(11, 16) : '–'],
    ['Worked', hours(f?.workMinutes)],
    ['Late', f?.lateMinutes ? span(f.lateMinutes) : '–'],
    ['Early', f?.earlyMinutes ? span(f.earlyMinutes) : '–'],
    ['Overtime', f?.overtimeMinutes ? hours(f.overtimeMinutes) : '–'],
    ['Paid', f ? String(f.pay) : '–'],
  ]
  const main = result.days.find((d) => d.date === date)
  const [a, b] = [show(main?.before ?? null), show(main?.after ?? null)]
  const others = result.days.filter((d) => d.date !== date)
  return (
    <div className={busy ? 'stack stale' : 'stack'} style={{ '--gap': '10px' } as React.CSSProperties}>
      <table className="time-outcome">
        <thead>
          <tr>
            <th />
            <th>Now</th>
            <th>After</th>
          </tr>
        </thead>
        <tbody>
          {a.map(([name, before], i) => (
            <tr key={name} data-changed={before !== b[i]![1] || undefined}>
              <th scope="row">{name}</th>
              <td className="num">{before}</td>
              <td className="num">{b[i]![1]}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {others.slice(0, 3).map((d) => (
        <Note key={d.date} tone="late">
          {showDay(d.date, 'full')} changes too: {d.before ? symbolInfo(d.before.symbol).name : 'no day'}
          {d.before?.workMinutes ? `, ${hours(d.before.workMinutes)}` : ''} becomes {d.after ? symbolInfo(d.after.symbol).name : 'no day'}
          {d.after?.workMinutes ? `, ${hours(d.after.workMinutes)}` : ''}. A punch now belongs to another day.
        </Note>
      ))}
      {others.length > 3 && <Note tone="late">{others.length - 3} more days change too, until {showDay(others.at(-1)!.date, 'full')}.</Note>}
    </div>
  )
}

export function CorrectionList({ rows, withDay, onDay }: { rows: CorrectionRow[]; withDay?: boolean; onDay?: (d: Day) => void }) {
  return (
    <ul className="time-corrections">
      {rows.map((c) => (
        <li key={c.id}>
          <Icon name={c.action === 'Removed' ? 'x-circle' : c.action === 'Moved' ? 'clock' : c.oldAt ? 'arrow-counter-clockwise' : 'plus-circle'} size={18} />
          <span>
            {withDay && (
              <button type="button" className="link" onClick={() => onDay?.(c.date)}>
                {showDay(c.date, 'short')}
              </button>
            )}{' '}
            <b>
              {c.action === 'Removed' ? `${c.oldAt?.slice(11, 16)} removed` : c.action === 'Moved' ? `${c.oldAt?.slice(11, 16)} moved to ${c.newAt?.slice(11, 16)}` : c.oldAt ? `${c.newAt?.slice(11, 16)} put back` : `${c.newAt?.slice(11, 16)} added`}
            </b>
            <span className="muted">. {c.reason}</span>
            <span className="faint sm" style={{ display: 'block' }}>
              {c.by ?? 'FaceMarq'}, {when(c.createdAt)}
              {c.requestId ? ', from a request' : ''}
            </span>
          </span>
        </li>
      ))}
    </ul>
  )
}

/** Says in sentences how the figures came about. */
function Why({ data }: { data: DayDetail }) {
  const { day, shift, rule } = data
  if (!day) return null
  const says: string[] = []
  const timed = shift?.earlyBefore != null
  const late = day.excused ? ' It was excused, so it does not count against the person.' : ''
  const firstIn = day.firstIn ? minutesOf(day.date, day.firstIn) : null
  const last = day.lastPunch && day.punches.length > 1 ? minutesOf(day.date, day.lastPunch) : null

  for (const a of data.allowances) says.push(`Approved request: ${a.leaveType ? `${a.leaveType}, ${a.leaveDays === 1 ? 'a full day' : `${a.leaveDays} day`}` : a.onDuty ? 'on duty elsewhere' : 'late or early excused'} (${a.reason}).`)
  if (day.isHoliday) says.push(`${data.holiday ?? 'It'} is a holiday in this person's calendar${day.punches.length ? ', and it was worked' : ', so the day is paid without work'}.`)
  else if (day.isRest) says.push(`It is a weekly off${data.onRoster ? ' in the roster' : ''}${day.punches.length ? ', and it was worked' : ', so the day is paid without work'}.`)
  if (shift && (day.punches.length || !day.isRest)) {
    const by = data.onRoster ? 'It was set in the roster.' : rule?.mode === 'Auto' ? (day.punches.length ? `The first punch chose it (automatic shifts, ${rule.autoGroup}).` : `It is the usual one of ${rule.autoGroup}; the first punch would decide.`) : 'It is the usual shift of this person.'
    says.push(`Shift ${shift.code}, ${shift.name}${timed ? `, runs from ${hhmm(shift.startsAt)} to ${hhmm(shift.endsAt)}` : ' has no fixed times'}. ${by}`)
  } else if (rule?.mode === 'Flexible') says.push('This person has flexible hours, so nothing is late or early.')

  if (firstIn != null && timed && rule?.lateApplies) {
    const grace = shift.lateAfter ?? shift.startsAt
    if (day.lateMinutes) says.push(`Came at ${hhmm(firstIn)}. Up to ${hhmm(grace)} is in time; after that minutes count from ${hhmm(shift.lateFrom ?? shift.startsAt)}, which makes ${span(day.lateMinutes)}.${late}`)
    else says.push(`Came at ${hhmm(firstIn)}, in time: late begins after ${hhmm(grace)}.`)
    if (day.earlyMinutes && last != null) says.push(`Left at ${hhmm(last)}, ${span(day.earlyMinutes)} before ${hhmm(shift.earlyBefore!)}.${late}`)
  } else if (firstIn != null && rule && !rule.lateApplies) says.push('Late and early are not counted for this person.')

  if (day.code === 'OnePunch') says.push(day.atWork ? 'The way out is still open, so there are no hours yet.' : `Only one punch, so the hours are unknown${day.pay === 0 ? ' and the day is not paid until someone corrects it' : ''}.`)
  if (day.punches.length > 2 && day.punches.length % 2 && !day.atWork) says.push(`The punch at ${hhmm(last!)} has no way out after it, so the time from then on is not known.`)
  if (day.workMinutes != null && rule) says.push(`${hours(day.workMinutes)} hours: ${{ FirstInToLastOut: 'from the first in to the last out, breaks included', EveryPair: 'every in to the next out, breaks left out', FirstToLastPunch: 'from the first punch to the last, breaks included' }[rule.hours]}${firstIn != null && timed && firstIn < shift.startsAt && !rule.earlyArrivalCounts ? '. Time before the shift does not count' : ''}.`)
  if (rule && day.workMinutes != null) says.push(!rule.overtimeApplies ? 'Overtime is not counted for this person.' : day.overtimeMinutes ? `${hours(day.overtimeMinutes)} hours count as overtime.` : 'There was no overtime.')
  if (!day.punches.length && day.code === 'Absent' && !day.isRest && !day.isHoliday && !data.allowances.length) says.push(day.date === today() ? 'No punch has arrived yet.' : 'No punch and no approved leave, so the day counts as absent.')
  if (daysBetween(day.date, today()) === 0 && day.atWork) says.push('Today is still running; the figures change with every punch.')
  return (
    <section className="stack" style={{ '--gap': '8px' } as React.CSSProperties}>
      <h3>Why this result</h3>
      <ul className="time-why">
        {says.map((s) => (
          <li key={s}>{s}</li>
        ))}
      </ul>
    </section>
  )
}
