import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router'
import type { PersonMonth as Data } from '@/api/time'
import { file, url, useApi } from '@/app/api'
import { screens } from '@/app/screens'
import { useSession } from '@/app/session'
import { type Day, addDays, daysBetween, firstOf, lastOf, monthOf, showDay, showMonth, today, weekday } from '@/lib/dates'
import { Avatar, Button, Empty, Icon, MonthStepper, Note, Page, Panel, Pill, Segmented, Skeleton, Table } from '@/ui'
import { CorrectionList, DayDrawer } from './DayDrawer.tsx'
import { Paper } from './Muster.tsx'
import { Clock, DayLine, Hours, hours, LineScale, rangeOf, span, stateOf, totalsOf, useAddress } from './parts.tsx'

export default function PersonMonth() {
  const id = Number(useParams().id)
  const a = useAddress()
  const month = a.get('month') ?? monthOf(today())
  const view = a.get('view') === 'table' ? 'table' : 'calendar'
  const { data, error, isPlaceholderData, refetch } = useApi<Data>(`time/people/${id}/month`, { month })
  const [open, setOpen] = useState<Day | null>(null)
  const [printing, setPrinting] = useState(false)
  const { company } = useSession()
  const p = data?.person
  const link = (n: { id: number }) => `/time/person/${n.id}?month=${month}${view === 'table' ? '&view=table' : ''}`
  const range = rangeOf(data?.days ?? [])
  useEffect(() => {
    document.title = `${p?.name ?? 'Attendance'} · FaceMarQ`
  }, [p?.name])

  return (
    <Page
      back={{ to: `/time/muster?month=${month}`, label: 'Muster' }}
      title={
        p ? (
          <span className="row" style={{ gap: 12 }}>
            <Avatar name={p.name} src={file(p.photoId)} size={44} />
            {p.name}
          </span>
        ) : (
          <span className="row" style={{ gap: 12, minHeight: 44 }}>
            Attendance
          </span>
        )
      }
      lead={p ? [p.empNo, p.unit, p.department, p.designation].filter(Boolean).join(' · ') : '\u00a0'}
      actions={
        <>
          <MonthStepper value={month} onChange={(m) => a.set({ month: m })} />
          <Button icon="printer" disabled={!data || isPlaceholderData} onClick={() => setPrinting(true)}>
            Print
          </Button>
          <Button icon="file-xls" href={url(`time/people/${id}/month/export`, { month })}>
            Excel
          </Button>
        </>
      }
    >
      <div className="row between wrap no-print">
        <Segmented
          label="Show as"
          value={view}
          onChange={(v) => a.set({ view: v === 'table' ? v : null })}
          options={[
            { value: 'calendar', label: 'Calendar', icon: 'calendar-dots' },
            { value: 'table', label: 'Table', icon: 'rows' },
          ]}
        />
        <nav className="row wrap" aria-label="Other people" style={{ gap: 6 }}>
          {p && screens.some((s) => s.path === 'people/:id') && (
            <Button kind="quiet" size="sm" to={`/people/${id}`}>
              Open person
            </Button>
          )}
          {data?.before && (
            <Button kind="quiet" size="sm" icon="arrow-left" to={link(data.before)}>
              {data.before.name}
            </Button>
          )}
          {data?.after && (
            <Button kind="quiet" size="sm" iconEnd="arrow-right" to={link(data.after)}>
              {data.after.name}
            </Button>
          )}
        </nav>
      </div>
      {data?.closed && <Note icon="lock-key">{showMonth(month)} is closed, so its days cannot be changed.</Note>}
      {error ? (
        <Note tone="absent" action={<Button size="sm" onClick={() => void refetch()}>Try again</Button>}>
          {error.message}
        </Note>
      ) : !data ? (
        <Skeleton h={420} r={12} />
      ) : (
        <div className={isPlaceholderData ? 'stack stale' : 'stack'} style={{ '--gap': '20px' } as React.CSSProperties}>
          <dl className="time-figures time-wide">
            {totalsOf(data.totals).map((t) => (
              <div key={t.key} title={t.help}>
                <dt>{t.label}</dt>
                <dd className="num">{t.value}</dd>
              </div>
            ))}
          </dl>
          {!data.days.length ? (
            <Empty icon="calendar-blank" title={`Nothing in ${showMonth(month)}`}>
              There are no worked out days for this month.
            </Empty>
          ) : view === 'calendar' ? (
            <MonthGrid month={month} data={data} onOpen={setOpen} />
          ) : (
            <Panel flush>
              <Table
                rows={data.days}
                rowKey={(d) => d.date}
                onRow={(d) => setOpen(d.date)}
                dense
                caption={`Days of ${showMonth(month)}`}
                columns={[
                  { key: 'date', head: 'Day', phone: 'title', width: 130, cell: (d) => <span className="nowrap">{showDay(d.date, 'weekday')} {Number(d.date.slice(8))}</span> },
                  { key: 'shift', head: 'Shift', width: 70, phone: 'hide', cell: (d) => (d.punches.length || !d.isRest ? d.shift : null) ?? <span className="faint">–</span> },
                  { key: 'line', head: <LineScale {...range} />, label: 'Timeline', phone: 'hide', cell: (d) => <DayLine compact day={d} range={range} /> },
                  { key: 'in', head: 'In', align: 'right', width: 74, cell: (d) => <Clock day={d.date} at={d.firstIn} /> },
                  { key: 'out', head: 'Out', align: 'right', width: 80, cell: (d) => <Clock day={d.date} at={d.punches.length > 1 ? d.lastPunch : null} /> },
                  { key: 'work', head: 'Worked', align: 'right', width: 84, cell: (d) => <Hours of={d.workMinutes} /> },
                  { key: 'late', head: 'Late', align: 'right', width: 84, phone: 'hide', cell: (d) => (d.lateMinutes ? span(d.lateMinutes) : <span className="faint">–</span>) },
                  { key: 'early', head: 'Early', align: 'right', width: 84, phone: 'hide', cell: (d) => (d.earlyMinutes ? span(d.earlyMinutes) : <span className="faint">–</span>) },
                  { key: 'ot', head: 'Overtime', align: 'right', width: 90, phone: 'hide', cell: (d) => <Hours of={d.overtimeMinutes} /> },
                  {
                    key: 'state',
                    head: 'Result',
                    phone: 'end',
                    width: 190,
                    cell: (d) => (
                      <span className="row nowrap" style={{ gap: 6 }}>
                        <Pill tone={stateOf(d).tone}>{stateOf(d).text}</Pill>
                        {d.corrected && <Icon name="pencil-simple" size={15} label="Corrected by hand" />}
                      </span>
                    ),
                  },
                ]}
              />
            </Panel>
          )}
          <Panel title="Corrections" sub={data.corrections.length ? undefined : 'No punch was added, moved or removed by hand this month.'}>
            {!!data.corrections.length && <CorrectionList rows={data.corrections} withDay onDay={setOpen} />}
          </Panel>
        </div>
      )}
      {printing && data && p && (
        <Paper upright title={`${p.name}, ${showMonth(month)}`} onDone={() => setPrinting(false)}>
          <p>{[company, `No. ${p.empNo}`, p.unit, p.department, p.designation].filter(Boolean).join(' · ')}</p>
          <table>
            <thead>
              <tr>
                {['Day', 'Result', 'Shift', 'In', 'Out', 'Worked', 'Late', 'Early', 'Overtime'].map((h) => (
                  <th key={h}>{h}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {data.days.map((d) => (
                <tr key={d.date}>
                  <td className="nowrap">
                    {showDay(d.date, 'weekday')} {Number(d.date.slice(8))}
                  </td>
                  <td>
                    {stateOf(d).text}
                    {d.corrected && ' *'}
                  </td>
                  <td>{d.punches.length || !d.isRest ? d.shift : ''}</td>
                  <td>{d.firstIn?.slice(11, 16)}</td>
                  <td>{d.punches.length > 1 && d.lastPunch?.slice(11, 16)}</td>
                  <td>{d.workMinutes != null && hours(d.workMinutes)}</td>
                  <td>{!!d.lateMinutes && span(d.lateMinutes)}</td>
                  <td>{!!d.earlyMinutes && span(d.earlyMinutes)}</td>
                  <td>{!!d.overtimeMinutes && hours(d.overtimeMinutes)}</td>
                </tr>
              ))}
            </tbody>
          </table>
          <p>
            {totalsOf(data.totals).map((t, i) => (
              <span key={t.key}>
                {i ? ' · ' : ''}
                {t.label} <b>{t.value}</b>
              </span>
            ))}
          </p>
          {data.days.some((d) => d.corrected) && <p>* Corrected by hand</p>}
          <div className="time-paper-sign">
            <span>Employee</span>
            <span>Checked by</span>
          </div>
        </Paper>
      )}
      {open && <DayDrawer id={id} date={open} onDate={setOpen} onClose={() => setOpen(null)} />}
      <p className="sr">
        <Link to="/time">Daily register</Link>
      </p>
    </Page>
  )
}

function MonthGrid({ month, data, onOpen }: { month: string; data: Data; onOpen: (d: Day) => void }) {
  const by = new Map(data.days.map((d) => [d.date, d]))
  const first = firstOf(month)
  const lead = (weekday(first) + 6) % 7
  const cells = Array.from({ length: Math.ceil((lead + daysBetween(first, lastOf(month)) + 1) / 7) * 7 }, (_, i) => addDays(first, i - lead))
  return (
    <div className="time-month" role="list" aria-label={showMonth(month)}>
      {['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'].map((d) => (
        <span key={d} className="time-month-dow" aria-hidden>
          {d}
        </span>
      ))}
      {cells.map((d) => {
        const day = by.get(d)
        const other = monthOf(d) !== month
        if (other || !day)
          return (
            <span key={d} className="time-month-day" data-other>
              {!other && <b className="num">{Number(d.slice(8))}</b>}
            </span>
          )
        const s = stateOf(day)
        return (
          <button key={d} type="button" role="listitem" className="time-month-day" data-tone={s.tone} data-today={d === today() || undefined} aria-label={`${showDay(d, 'full')}: ${s.text}`} onClick={() => onOpen(d)}>
            <span className="row between">
              <b className="num">{Number(d.slice(8))}</b>
              <span className="time-tgrid-cell" data-tone={s.tone}>
                {day.symbol === 'A' && d === today() ? '–' : day.atWork ? 'In' : day.symbol}
              </span>
            </span>
            <span className="time-month-more">
              {!!day.punches.length && (
                <span className="num">
                  {day.firstIn?.slice(11, 16) ?? '–'} – {day.punches.length > 1 ? day.lastPunch?.slice(11, 16) : '?'}
                </span>
              )}
              <span className="faint">{day.workMinutes != null ? `${hours(day.workMinutes)} h${day.lateMinutes ? `, ${span(day.lateMinutes)} late` : day.overtimeMinutes ? `, ${hours(day.overtimeMinutes)} over` : ''}` : day.punches.length ? '' : s.text}</span>
            </span>
            {day.corrected && <Icon name="pencil-simple" size={14} label="Corrected" className="ico time-month-mark" />}
          </button>
        )
      })}
    </div>
  )
}
