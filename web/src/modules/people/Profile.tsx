import { useEffect, useState } from 'react'
import { useLocation, useParams, useSearchParams } from 'react-router'
import type { PersonDay, PersonDetail, PersonMonth } from '@/api/people'
import { call, file, url, useApi, useSend } from '@/app/api'
import { useSession } from '@/app/session'
import { eachDay, firstOf, lastOf, type Month, monthOf, showDay, today, weekday } from '@/lib/dates'
import { FacePanel } from '@/modules/faces/FacePanel'
import { Avatar, Button, confirm, DefList, Empty, Icon, IconButton, Menu, MonthStepper, Note, Page, Panel, Pill, Skeleton, Stat, Tabs, type Tone, count } from '@/ui'
import { StatePill } from './Directory'
import { BlockDialog, LeaveDialog, MoveDialog, ReturnDialog } from './dialogs'
import './people.css'
import { PhotoDialog, PinDialog } from './Photo'
import { Details } from './Details'
import { DocumentsTab, HistoryTab, RulesTab, TerminalsTab, UnitsTab } from './records'
import { age, reasons, restWords, shiftWords, stateOf, whenWords } from './words'

type Tab = 'overview' | 'details' | 'rules' | 'units' | 'documents' | 'faces' | 'terminals' | 'history'

export default function Profile() {
  const id = Number(useParams().id)
  const { state } = useLocation() as { state: { list?: string } | null }
  const { can } = useSession()
  const [params, setParams] = useSearchParams()
  const [action, setAction] = useState<'move' | 'block' | 'leave' | 'return' | 'photo' | 'pin' | null>(null)
  const query = useApi<PersonDetail>(Number.isInteger(id) ? `people/${id}` : null, {}, { keep: false })
  const d = query.data
  // asked for together with the person, so the calendar is there from the first moment
  useApi<PersonMonth>(Number.isInteger(id) && can('time.view') ? `people/${id}/month` : null, { month: firstOf(monthOf(today())) })
  const erase = useSend<void>(() => call('POST', `people/${id}/erase`), { areas: ['people'], done: 'Personal data erased' })
  const unblock = useSend<void>(() => call('POST', 'people/unblock', { ids: [id] }), { areas: ['people'], done: 'Unblocked. New punches count again' })

  const back = { to: `/people${state?.list ?? ''}`, label: 'People' }
  const name = d?.row.name
  useEffect(() => {
    if (name) document.title = `${name} · FaceMarQ`
  }, [name])
  if (query.error || !Number.isInteger(id))
    return (
      <Page title="Person" back={back}>
        <Panel>
          <Empty icon="user" title="This person cannot be shown" action={query.error?.status === 404 || !query.error ? undefined : <Button onClick={() => void query.refetch()}>Try again</Button>}>
            {query.error?.message ?? 'The address is not complete.'}
          </Empty>
        </Panel>
      </Page>
    )
  if (!d) return <Loading back={back} />

  const p = d.row
  const left = p.state === 'Left'
  const blocked = !!p.blockedFrom && (!p.blockedUntil || p.blockedUntil >= today())
  const history = can('people.edit', 'audit.view')
  const tabs = [
    { value: 'overview' as const, label: 'Overview', hidden: !can('time.view') },
    { value: 'details' as const, label: 'Details' },
    { value: 'rules' as const, label: 'Working rules' },
    { value: 'units' as const, label: 'Units' },
    { value: 'documents' as const, label: 'Documents', count: d.documents || undefined },
    { value: 'faces' as const, label: 'Face' },
    { value: 'terminals' as const, label: 'Terminals', count: d.terminals || undefined },
    { value: 'history' as const, label: 'History', hidden: !history },
  ].filter((t) => !t.hidden)
  const tab: Tab = tabs.find((t) => t.value === params.get('tab'))?.value ?? tabs[0]!.value
  const show = (t: Tab) => setParams(t === tabs[0]!.value ? {} : { tab: t }, { replace: true, state })
  const target = { target: { ids: [id], name: p.name }, onClose: () => setAction(null) }

  return (
    <Page
      back={back}
      title={
        <span className="profile-name">
          {can('people.edit') ? (
            <button type="button" className="photo-button" aria-label={p.photoId ? 'Change the photo' : 'Add a photo'} onClick={() => setAction('photo')}>
              <Avatar name={p.name} src={file(p.photoId)} size={76} />
              <Icon name="camera" size={24} />
            </button>
          ) : (
            <Avatar name={p.name} src={file(p.photoId)} size={76} />
          )}
          <span className="profile-who">
            <span className="profile-line">
              {p.name} <StatePill person={p} />
              {!p.hasFace && !left && <Pill tone="miss">No face</Pill>}
            </span>
            <span className="profile-sub">{[p.empNo, p.designation, p.department, p.unit].filter(Boolean).join(', ')}</span>
          </span>
        </span>
      }
      actions={
        <>
          {left && can('people.leave') && (
            <Button icon="arrow-counter-clockwise" onClick={() => setAction('return')}>
              Take back
            </Button>
          )}
          {!left && can('people.move') && (
            <Button icon="swap" onClick={() => setAction('move')}>
              Transfer
            </Button>
          )}
          {(can('people.edit', 'people.block', 'people.leave') || (left && can('people.erase'))) && (
            <Menu
              trigger={
                <Button iconEnd="caret-down">
                  More
                </Button>
              }
              items={[
                { label: p.photoId ? 'Change the photo' : 'Add a photo', icon: 'camera', hidden: !can('people.edit'), onSelect: () => setAction('photo') },
                { label: d.hasPin ? 'Change the kiosk PIN' : 'Set a kiosk PIN', icon: 'key', hidden: !can('people.edit') || left, onSelect: () => setAction('pin') },
                { separator: true, hidden: !can('people.edit') || (left && !can('people.erase')) },
                { label: blocked ? 'Change the block' : 'Block', icon: 'prohibit', hidden: !can('people.block') || left, onSelect: () => setAction('block') },
                { label: 'Unblock', icon: 'lock-open', hidden: !can('people.block') || !blocked, onSelect: () => unblock.mutate() },
                { label: 'Mark as left', icon: 'sign-out', danger: true, hidden: !can('people.leave') || !!p.leftOn, onSelect: () => setAction('leave') },
                { label: 'Take back', icon: 'arrow-counter-clockwise', hidden: !can('people.leave') || left || !p.leftOn, onSelect: () => setAction('return') },
                {
                  label: 'Erase personal data',
                  icon: 'eraser',
                  danger: true,
                  hidden: !left || !can('people.erase'),
                  onSelect: () =>
                    void confirm({
                      title: `Erase the personal data of ${p.name}?`,
                      body: `Name, photo, face, phone, private details and documents are deleted for good. The attendance of the past stays under the number ${p.empNo}. This cannot be undone, also not from FaceMarQ's history.`,
                      action: 'Erase for good',
                      danger: true,
                      type: p.empNo,
                    }).then((ok) => ok && erase.mutate()),
                },
              ]}
            />
          )}
        </>
      }
    >
      {blocked && !left && (
        <Note tone="absent" icon="prohibit" action={can('people.block') && <Button size="sm" busy={unblock.isPending} onClick={() => unblock.mutate()}>Unblock</Button>}>
          <b>
            Blocked {p.blockedFrom! > today() ? `from ${showDay(p.blockedFrom)}` : `since ${showDay(p.blockedFrom)}`}
            {p.blockedUntil && ` until ${showDay(p.blockedUntil)}`}.
          </b>{' '}
          {d.blockReason}
        </Note>
      )}
      {p.leftOn && (
        <Note tone="away" icon="sign-out">
          <b>
            {left ? 'Left' : 'Leaves after'} {showDay(p.leftOn)}
            {p.leftReason && `, ${reasons[p.leftReason].toLowerCase()}`}.
          </b>{' '}
          {d.leftNote}
        </Note>
      )}
      {p.movesOn && (
        <Note icon="swap" action={<Button size="sm" onClick={() => show('units')}>See transfers</Button>}>
          Moves to {p.movesTo} on {showDay(p.movesOn)}.
        </Note>
      )}
      <Tabs label={`About ${p.name}`} value={tab} onChange={show} tabs={tabs} />
      {tab === 'overview' && <Overview detail={d} onRules={() => show('rules')} />}
      {tab === 'details' && <Details detail={d} />}
      {tab === 'rules' && <RulesTab id={id} person={p} />}
      {tab === 'units' && <UnitsTab id={id} person={p} onMove={can('people.move') && !left ? () => setAction('move') : undefined} />}
      {tab === 'documents' && <DocumentsTab id={id} />}
      {tab === 'faces' && <FacePanel employeeId={id} />}
      {tab === 'terminals' && <TerminalsTab id={id} person={p} />}
      {tab === 'history' && <HistoryTab id={id} />}

      {action === 'move' && <MoveDialog {...target} />}
      {action === 'block' && <BlockDialog {...target} now={blocked ? { from: p.blockedFrom, until: p.blockedUntil, reason: d.blockReason } : undefined} />}
      {action === 'leave' && <LeaveDialog {...target} />}
      {action === 'return' && <ReturnDialog {...target} leftOn={p.leftOn} />}
      {action === 'photo' && <PhotoDialog id={id} name={p.name} photo={file(p.photoId)} onClose={() => setAction(null)} />}
      {action === 'pin' && <PinDialog id={id} name={p.name} has={d.hasPin} onClose={() => setAction(null)} />}
    </Page>
  )
}

const Loading = ({ back }: { back: { to: string; label: string } }) => (
  <Page
    back={back}
    title={
      <span className="profile-name">
        <Skeleton w={76} h={76} r={18} />
        <span className="stack" style={{ gap: 9 }}>
          <Skeleton w={210} h={24} />
          <Skeleton w={150} />
        </span>
      </span>
    }
  >
    <Skeleton h={300} r={12} />
  </Page>
)

/* ---------------------------------------------------------------- overview */

const symbols: Record<string, [string, Tone]> = {
  P: ['Present', 'ok'],
  Lt: ['Late', 'late'],
  EE: ['Left early', 'late'],
  LE: ['Late and left early', 'late'],
  PX: ['One punch only', 'miss'],
  HD: ['Half day', 'half'],
  A: ['Absent', 'absent'],
  WO: ['Weekly off', 'away'],
  WOP: ['Worked on a weekly off', 'ok'],
  HO: ['Holiday', 'holiday'],
  HOP: ['Worked on a holiday', 'ok'],
  OD: ['On duty elsewhere', 'leave'],
}
/** Today nobody is absent yet; the day is still running. */
const about = (d: PersonDay): [name: string, tone: Tone, short: string] => {
  if (d.symbol === 'A' && d.date === today()) return ['Not in yet', 'away', '–']
  if (d.symbol === 'PX' && d.atWork) return ['At work', 'ok', 'P']
  const [name, tone] = symbols[d.symbol] ?? [d.leave ?? 'Leave', 'leave' as Tone]
  return [d.leave && symbols[d.symbol] ? `${name}, ${d.leave}` : name, tone, d.symbol]
}
const clock = (at: string | null) => at?.slice(11, 16) ?? '–'
const span = (m: number) => (m < 60 ? `${m} min` : `${Math.floor(m / 60)} h${m % 60 ? ` ${m % 60} min` : ''}`)
const sources = { Terminal: 'Terminal', Kiosk: 'Kiosk', Phone: 'Phone', Manual: 'Added by hand', Import: 'Imported' }
const verified = { Unknown: '', Face: 'face', Card: 'card', Finger: 'finger', Pin: 'PIN' }

function Overview({ detail, onRules }: { detail: PersonDetail; onRules: () => void }) {
  const p = detail.row
  const { can } = useSession()
  const newest = monthOf(p.leftOn && p.leftOn < today() ? p.leftOn : today())
  const [month, setMonth] = useState<Month>(newest)
  const [picked, setPicked] = useState<string | null>(null)
  const { data, error, isPlaceholderData, refetch } = useApi<PersonMonth>(`people/${p.id}/month`, { month: firstOf(month) })
  const days = new Map(data?.days.map((d) => [d.date, d]))
  const day = days.get(picked ?? '') ?? (isPlaceholderData ? undefined : data?.days.at(-1))
  const years = age(p.joinDate)
  const born = age(p.birthDate)
  return (
    <div className="profile-grid">
      <Panel title="Attendance" actions={<MonthStepper value={month} onChange={(m) => (setMonth(m), setPicked(null))} max={newest} min={p.joinDate ? monthOf(p.joinDate) : undefined} />}>
        {error ? (
          <Empty icon="warning-circle" title="The month could not be loaded" action={<Button onClick={() => void refetch()}>Try again</Button>}>
            {error.message}
          </Empty>
        ) : (
          <>
            <div className="month" style={isPlaceholderData ? { opacity: 0.55 } : undefined}>
              {['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'].map((w) => (
                <span key={w}>{w}</span>
              ))}
              {eachDay(firstOf(month), lastOf(month)).map((date, i) => {
                const d = days.get(date)
                const place = i ? undefined : { gridColumnStart: weekday(date) || 7 }
                const n = Number(date.slice(8))
                if (!d)
                  return (
                    <i key={date} style={place}>
                      <small>{n}</small>
                      {!data && <Skeleton w={18} h={12} />}
                    </i>
                  )
                const [name, tone, short] = about(d)
                return (
                  <button key={date} type="button" style={place} data-tone={tone} data-today={date === today() || undefined} aria-pressed={day?.date === date} aria-label={`${showDay(date, 'full')}: ${name}`} onClick={() => setPicked(date)}>
                    <small>{n}</small>
                    <b>{short}</b>
                  </button>
                )
              })}
            </div>
            {data && !data.days.length && <p className="muted" style={{ marginTop: 14 }}>No attendance was worked out for this month.</p>}
            {day && (
              <div className="day-detail">
                <b>{showDay(day.date, 'full')}</b>
                <Pill tone={about(day)[1]}>{about(day)[0]}</Pill>
                {day.shift && <span>Shift {day.shift}</span>}
                {day.firstIn && <span className="num">In {clock(day.firstIn)}</span>}
                {day.lastOut && <span className="num">Out {clock(day.lastOut)}</span>}
                {!!day.workMinutes && <span>{span(day.workMinutes)} worked</span>}
                {day.lateMinutes > 0 && !day.excused && <span>{span(day.lateMinutes)} late</span>}
                {day.earlyMinutes > 0 && !day.excused && <span>{span(day.earlyMinutes)} early</span>}
                {day.overtimeMinutes > 0 && <span>{span(day.overtimeMinutes)} overtime</span>}
                {day.corrected && <span>Corrected by hand</span>}
                <Button size="sm" kind="quiet" iconEnd="arrow-right" to={url('time', { from: day.date, to: day.date, q: p.empNo }).replace('/api', '')}>
                  Open in the register
                </Button>
              </div>
            )}
          </>
        )}
      </Panel>
      <div className="stack">
        <Panel title={month === monthOf(today()) ? 'This month so far' : 'Month in figures'}>
          <div className="stats">
            <Stat label="Paid days" value={data ? count(data.totals.paid) : null} />
            <Stat label="Present" tone="ok" value={data ? count(data.totals.worked) : null} />
            <Stat label="Absent" tone="absent" value={data ? count(data.totals.absent) : null} />
            <Stat label="Late" tone="late" value={data?.totals.late} detail={data?.lateMinutes ? span(data.lateMinutes) : undefined} />
            <Stat label="Leave" tone="leave" value={data ? count(data.totals.leave) : null} />
            <Stat label="On duty" tone="leave" value={data?.totals.duty} />
            <Stat label="One punch" tone="miss" value={data?.totals.single} />
            <Stat label="Hours" value={data ? `${count(Math.floor(data.totals.workMinutes / 60))}` : null} unit="h" />
            <Stat label="Overtime" value={data ? `${count(Math.floor(data.totals.overtimeMinutes / 60))}` : null} unit="h" />
          </div>
        </Panel>
        <Panel title="Last punches">
          {data && !data.lastPunches.length ? (
            <p className="muted">No punch has ever arrived.</p>
          ) : (
            <ul className="lines">
              {(data?.lastPunches ?? []).slice(0, 5).map((x) => (
                <li key={x.at + x.source}>
                  <div className="grow">
                    <b className="num">{whenWords(x.at)}</b>
                    <span>{[x.terminal ?? sources[x.source], verified[x.verified]].filter(Boolean).join(', ')}</span>
                  </div>
                  {x.state === 'Refused' || x.state === 'Waiting' ? <Pill tone={x.state === 'Refused' ? 'absent' : 'late'}>{x.state === 'Refused' ? 'Not counted' : 'Waiting'}</Pill> : x.direction !== 'None' && <span className="muted">{x.direction}</span>}
                </li>
              ))}
              {!data && [0, 1, 2].map((i) => <li key={i}><Skeleton h={34} /></li>)}
            </ul>
          )}
        </Panel>
        <Panel title="At a glance" actions={<IconButton icon="arrow-right" size="sm" label="Working rules" onClick={onRules} />}>
          <DefList
            rows={[
              ['Working rule', p.rule ? shiftWords(p.rule) : 'None'],
              ['Weekly offs', p.rule && restWords(p.rule.rest)],
              ['Joined', p.joinDate && `${showDay(p.joinDate)}${years ? `, ${years} ${years === 1 ? 'year' : 'years'} ago` : ''}`],
              born != null && ['Age', born],
              ['Phone', can('people.view') && p.phone],
              detail.userName != null && ['User account', detail.userName],
              ['State', stateOf(p).label],
            ]}
          />
        </Panel>
      </div>
    </div>
  )
}
