import { useEffect, useState } from 'react'
import { useNavigate } from 'react-router'
import type { MyDay, MyMonth, MyTotals } from '@/api/requests'
import { useApi } from '@/app/api'
import { addMonths, daysBetween, firstOf, monthOf, showDay, showMonth, today, weekday } from '@/lib/dates'
import { Button, DayStrip, Drawer, Icon, MonthStepper, Note, Page, Panel, Pill, Skeleton } from '@/ui'
import { gap, useAddress } from '../requests/parts'
import { days, hours, num, span, time } from '../requests/words'
import './me.css'
import { dayName, dayWords, facts, headline, lineOf, shiftOf, SOURCES } from './words'

/** Today at a glance, and the month behind it. */
export default function MyAttendance() {
  const a = useAddress()
  const month = /^\d{4}-\d{2}$/.test(a.get('month') ?? '') ? a.get('month')! : monthOf(today())
  const { data: d, error, isPlaceholderData, refetch } = useApi<MyMonth>('me/month', { month }, { every: 60_000 })
  const open = d?.days.find((x) => x.date === a.get('day')) ?? (d?.today.day.date === a.get('day') ? d?.today.day : undefined)
  if (error && !d)
    return (
      <Page title="My attendance">
        <Note tone="absent" action={<Button size="sm" onClick={() => void refetch()}>Try again</Button>}>
          {error.message}
        </Note>
      </Page>
    )
  return (
    <Page title={d ? `Hello, ${d.name.split(' ')[0]}` : 'My attendance'} lead={showDay(today(), 'long')}>
      {!!d?.toDecide && (
        <Note
          icon="tray"
          action={
            <Button size="sm" kind="tint" to="/me/decide">
              Open
            </Button>
          }
        >
          {d.toDecide === 1 ? '1 request waits for your decision.' : `${d.toDecide} requests wait for your decision.`}
        </Note>
      )}
      <div className="split me-split">
        <div className="stack" style={gap(20)}>
          <Today data={d} />
          <Panel
            title="Month"
            actions={<MonthStepper value={month} onChange={(m) => a.set({ month: m === monthOf(today()) ? null : m })} max={addMonths(monthOf(today()), 12)} />}
          >
            <Month month={month} days={isPlaceholderData ? undefined : d?.days} onDay={(day) => a.set({ day })} />
          </Panel>
        </div>
        <Panel title={showMonth(month)} sub={isPlaceholderData || !d ? ' ' : d.closed ? 'This month is closed' : month === monthOf(today()) ? 'Until now' : month > monthOf(today()) ? 'Not begun yet' : 'Not closed yet'}>
          <Totals totals={isPlaceholderData ? undefined : d?.totals} />
        </Panel>
      </div>
      {open && d && <DayDrawer day={open} closed={d.closed} onClose={() => a.set({ day: null })} />}
    </Page>
  )
}

/** Counts on between two answers of the server. */
function useSoFar(d: MyMonth | undefined) {
  const [, tick] = useState(0)
  const [read, setRead] = useState(() => performance.now())
  useEffect(() => setRead(performance.now()), [d])
  useEffect(() => {
    const t = setInterval(() => tick((n) => n + 1), 15_000)
    return () => clearInterval(t)
  }, [])
  if (d?.today.soFar == null) return null
  return d.today.soFar + (d.today.day.atWork ? Math.floor(Math.max(0, performance.now() - read) / 60_000) : 0)
}

function Today({ data: d }: { data?: MyMonth }) {
  const soFar = useSoFar(d)
  if (!d) return <section className="panel me-today" aria-busy><Skeleton w="45%" h={26} /><Skeleton h={54} /></section>
  const t = d.today.day
  const line = lineOf(t)
  const state = dayWords(t)
  const late = facts(t)
  return (
    <section className="panel me-today" aria-label="Today">
      <div className="me-now">
        <div className="grow">
          <h2>{headline(t)}</h2>
          <p className="muted">
            {shiftOf(t)}
            {t.date !== today() && ', begun yesterday'}
          </p>
        </div>
        <div className="me-hours" data-on={t.atWork || undefined}>
          <b className="num">{hours(soFar ?? 0)}</b>
          <span>{t.atWork ? 'hours so far' : 'hours today'}</span>
        </div>
      </div>
      <DayStrip {...line} />
      <div className="me-marks">
        {t.punches.map((p, i) => (
          <span key={p.at} className="me-mark" data-waiting={p.waiting || undefined}>
            <Icon name={p.waiting ? 'hourglass-medium' : i % 2 ? 'sign-out' : 'sign-in'} size={17} />
            <b className="num">{time(p.at)}</b>
            {p.waiting && 'waiting'}
          </span>
        ))}
        {!t.punches.length && <span className="faint">No punch yet</span>}
        {late && <Pill tone={state.tone}>{late}</Pill>}
      </div>
      <div className="me-do">
        {d.mayPunch && (
          <Button kind="primary" size="lg" icon="fingerprint" to="/me/punch">
            Punch
          </Button>
        )}
        <Button size="lg" icon="suitcase-rolling" to="/me/requests?new=Leave">
          Ask for leave
        </Button>
        <Button size="lg" icon="clock-countdown" to={`/me/requests?new=MissedPunch&day=${t.date}`}>
          Missed punch
        </Button>
      </div>
    </section>
  )
}

const WEEK = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun']
function Month({ month, days, onDay }: { month: string; days?: MyDay[]; onDay: (d: string) => void }) {
  const lead = (weekday(firstOf(month)) + 6) % 7
  const count = daysBetween(firstOf(month), firstOf(addMonths(month, 1)))
  const now = today()
  // always six weeks, so that the page keeps its height from month to month
  return (
    <div className="me-month">
      {WEEK.map((w) => (
        <span key={w} className="me-dow" aria-hidden>
          {w}
        </span>
      ))}
      {Array.from({ length: 42 }, (_, i) => {
        const d = days?.[i - lead]
        if (i < lead || i >= lead + count) return <span key={i} className="me-none" />
        if (!d) return <span key={i} className="me-day" aria-hidden><span className="me-date num">{i - lead + 1}</span></span>
        const s = dayWords(d)
        const known = d.punches.filter((p) => !p.waiting)
        return (
          <button key={i} type="button" className="me-day" data-tone={s.symbol ? s.tone : undefined} data-today={d.date === now || undefined} data-later={d.date > now || undefined} onClick={() => onDay(d.date)} aria-label={`${showDay(d.date, 'long')}: ${s.text}`}>
            <span className="me-date num">{Number(d.date.slice(8))}</span>
            <span className="me-symbol">{s.symbol}</span>
            <span className="me-inout num">{known.length ? `${time(known[0]!.at)}${known.length > 1 ? `–${time(known.at(-1)!.at)}` : ''}` : d.date > now && d.shift ? d.shift : ''}</span>
          </button>
        )
      })}
    </div>
  )
}

function Totals({ totals: t }: { totals?: MyTotals }) {
  const rows: [string, string | undefined, string?][] = [
    ['Days worked', t && num(t.present), 'ok'],
    ['Leave', t && num(t.leave), 'leave'],
    ['Duty elsewhere', t && num(t.duty), 'holiday'],
    ['Weekly offs and holidays', t && num(t.off), 'away'],
    ['Absent', t && num(t.absent), 'absent'],
    ['A punch is missing', t && num(t.onePunch), 'miss'],
    ['Came late', t && num(t.late), 'late'],
    ['Hours worked', t && hours(t.workMinutes)],
    ['Overtime', t && hours(t.overtimeMinutes)],
  ]
  return (
    <>
      <dl className="me-totals">
        {rows.map(([name, value, tone]) => (
          <div key={name} data-none={value === '0' || value === '0:00' || undefined}>
            <dt>
              {tone ? <span className="dot" data-tone={tone} /> : <Icon name="clock" size={15} className="faint" />}
              {name}
            </dt>
            <dd className="num">{value ?? ' '}</dd>
          </div>
        ))}
        <div className="me-paid">
          <dt>Paid days</dt>
          <dd className="num">{t ? num(t.paid) : ' '}</dd>
        </div>
      </dl>
    </>
  )
}

function DayDrawer({ day: d, closed, onClose }: { day: MyDay; closed: boolean; onClose: () => void }) {
  const go = useNavigate()
  const s = dayWords(d)
  const late = facts(d)
  const past = d.date <= today()
  const ask = (kind: string) => void go(`/me/requests?new=${kind}&day=${d.date}`)
  const figures: [string, string][] = [
    ['Worked', hours(d.work)],
    ['Late', d.late ? span(d.late) : '–'],
    ['Left early', d.early ? span(d.early) : '–'],
    ['Overtime', d.overtime ? span(d.overtime) : '–'],
  ]
  return (
    <Drawer open onClose={onClose} width={440} title={dayName(d.date)} sub={shiftOf(d)}>
      <div className="stack" style={gap(20)}>
        <div className="row wrap" style={{ gap: 8 }}>
          <Pill tone={s.tone}>{s.text}</Pill>
          {late && <span className="muted">{late}</span>}
          {d.corrected && (
            <Pill tone="brand" icon="pencil-simple">
              Corrected
            </Pill>
          )}
        </div>
        {(d.punches.length > 0 || d.timed) && <DayStrip {...lineOf(d)} />}
        {d.punches.length > 0 && (
          <ul className="rq-lines">
            {d.punches.map((p, i) => (
              <li key={p.at}>
                <Icon name={p.waiting ? 'hourglass-medium' : i % 2 ? 'sign-out' : 'sign-in'} size={18} className="faint" />
                <b className="num">{time(p.at)}</b>
                <span className="grow muted">{p.waiting ? 'Waits for approval' : i % 2 ? 'Out' : 'In'}</span>
                <span className="faint sm">{SOURCES[p.source]}</span>
              </li>
            ))}
          </ul>
        )}
        {past && d.punches.length > 0 && (
          <dl className="me-figures">
            {figures.map(([k, v]) => (
              <div key={k}>
                <dt>{k}</dt>
                <dd className="num">{v}</dd>
              </div>
            ))}
          </dl>
        )}
        {!d.employed ? null : closed && past ? (
          <Note icon="lock-key">This month is closed. Speak to your HR office if something is wrong.</Note>
        ) : (
          <div className="stack" style={gap(8)}>
            <h4>{past ? 'Is something wrong?' : 'Plans for this day?'}</h4>
            {past && (
              <Button icon="fingerprint" onClick={() => ask('MissedPunch')}>
                A punch is missing
              </Button>
            )}
            {past && (d.late > 0 || d.early > 0) && !d.excused && (
              <Button icon="clock-countdown" onClick={() => ask('LateOrEarly')}>
                Ask to excuse it
              </Button>
            )}
            <Button icon="suitcase-rolling" onClick={() => ask('Leave')}>
              Ask for leave
            </Button>
            <Button icon="briefcase" onClick={() => ask('Duty')}>
              I {past ? 'was' : 'will be'} on duty elsewhere
            </Button>
            {!past && (
              <Button icon="swap" onClick={() => ask('ShiftChange')}>
                Ask for another shift
              </Button>
            )}
          </div>
        )}
      </div>
    </Drawer>
  )
}
