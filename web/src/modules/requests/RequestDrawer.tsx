import { type ReactNode, useState } from 'react'
import { Link } from 'react-router'
import type { DecideRequests, Decision, DecisionResult, RequestDay, RequestDetail, RequestRow } from '@/api/requests'
import { call, fieldError, file, useApi, useSend } from '@/app/api'
import { useSession } from '@/app/session'
import { monthOf, showDay } from '@/lib/dates'
import { Avatar, Button, Drawer, hhmm, Icon, Meter, Note, Pill, Tag, toast } from '@/ui'
import { gap, History, Loading, useShowError, Words } from './parts'
import { days, daysWords, hours, KINDS, names, num, peopleWord, span, stateWords, time, when } from './words'

/** Sends a decision on one request or many, and says what came of it. */
export function useDecide(after?: () => void) {
  return useSend((x: DecideRequests) => call<DecisionResult>('POST', 'requests/decide', x), {
    areas: ['requests', 'time', 'me'],
    after: (r, x) => {
      const done = r.done - r.passedOn
      const words: Record<Decision, string> = { Approve: 'approved', Reject: 'rejected', SendBack: 'sent back', Revoke: 'taken back', Keep: 'kept as approved' }
      const said = [done > 0 && (done === 1 && x.ids.length === 1 ? sentence(words[x.decision]) : `${num(done)} ${words[x.decision]}`), r.passedOn > 0 && (x.ids.length === 1 ? 'Approved, and on to the next person' : `${num(r.passedOn)} went on to the next person`)].filter(Boolean).join(', ')
      if (said) toast.ok(said)
      if (r.problems.length) toast.error(r.problems.length === 1 ? `${r.problems[0]!.name}: ${r.problems[0]!.problem}` : `${r.problems.length} could not be decided. ${r.problems[0]!.name}: ${r.problems[0]!.problem}`)
      after?.()
    },
  })
}
const sentence = (s: string) => s.charAt(0).toUpperCase() + s.slice(1)

export const titleOf = (r: RequestRow) => (r.kind === 'Leave' ? (r.leaveType ?? 'Leave') : KINDS[r.kind].name)

/** What exactly is asked for, in one line. */
export function askedFor(r: RequestRow): ReactNode {
  if (r.kind === 'MissedPunch') return [r.inAt && `In ${time(r.inAt)}`, r.outAt && `Out ${time(r.outAt)}${r.outAt.slice(0, 10) > r.firstDay ? ' next morning' : ''}`].filter(Boolean).join(', ')
  if (r.kind === 'LateOrEarly') return 'To be excused'
  if (r.kind === 'ShiftChange') return `Shift ${r.shift}${r.days > 1 ? ` · ${days(r.days)}` : ''}`
  return days(r.days)
}

export const ANSWERS: Record<'Reject' | 'SendBack' | 'Revoke', string[]> = {
  Reject: ['Too many people are away then', 'Nothing left of this leave', 'The times do not match'],
  SendBack: ['Can it be another day?', 'Who takes over your work?', 'Please check the time'],
  Revoke: ['Asked for by the person', 'Entered by mistake', 'Plans have changed'],
}

export function RequestDrawer({ id, onClose }: { id: number; onClose: () => void }) {
  const me = useSession()
  const { data: d, error } = useApi<RequestDetail>(`requests/${id}`, {}, { keep: false })
  const [note, setNote] = useState('')
  const [asking, setAsking] = useState<Decision | null>(null)
  const [allDays, setAllDays] = useState(false)
  const send = useDecide(onClose)
  const noteBox = useShowError(send.error)
  const decide = (decision: Decision) => {
    setAsking(decision)
    send.mutate({ ids: [id], decision, note: note.trim() || null })
  }
  const r = d?.row
  const state = r && stateWords(r.state, r.cancelAsked)
  const open = r?.state === 'Waiting' && r.mayDecide
  const cancel = !!r?.cancelAsked && !!d?.mayRevoke
  const revoke = r?.state === 'Approved' && !cancel && !!d?.mayRevoke
  const busy = (x: Decision) => send.isPending && asking === x
  const options = open ? [...ANSWERS.SendBack.slice(0, 2), ANSWERS.Reject[0]!] : ANSWERS.Revoke

  return (
    <Drawer
      open
      onClose={onClose}
      width={560}
      dirty={!!note.trim() && !send.isSuccess}
      lead={r && <Avatar name={r.name} src={file(r.photoId)} size={44} />}
      title={r?.name ?? 'Request'}
      sub={r && [r.empNo, r.unit, r.department].filter(Boolean).join(' · ')}
      footer={
        open ? (
          <>
            <Button kind="danger-quiet" icon="x" busy={busy('Reject')} disabled={send.isPending} onClick={() => decide('Reject')}>
              Reject
            </Button>
            <Button icon="question" busy={busy('SendBack')} disabled={send.isPending} onClick={() => decide('SendBack')}>
              Ask
            </Button>
            <Button kind="primary" icon="check" busy={busy('Approve')} disabled={send.isPending || d!.closed} onClick={() => decide('Approve')}>
              Approve
            </Button>
          </>
        ) : cancel ? (
          <>
            <Button busy={busy('Keep')} disabled={send.isPending} onClick={() => decide('Keep')}>
              Leave it approved
            </Button>
            <Button kind="primary" icon="arrow-counter-clockwise" busy={busy('Revoke')} disabled={send.isPending || d!.closed} onClick={() => decide('Revoke')}>
              Cancel it
            </Button>
          </>
        ) : revoke ? (
          <Button kind="danger-quiet" icon="arrow-counter-clockwise" busy={busy('Revoke')} disabled={send.isPending || d!.closed} onClick={() => decide('Revoke')}>
            Take the approval back
          </Button>
        ) : undefined
      }
    >
      {error && <Note tone="absent">{error.message}</Note>}
      {!d && !error && <Loading rows={5} h={64} />}
      {d && r && state && (
        <div className="stack" style={gap(22)}>
          <section className="rq-subject" data-tone={KINDS[r.kind].tone}>
            <span className="rq-badge">
              <Icon name={KINDS[r.kind].icon} size={24} fill />
            </span>
            <div className="grow">
              <h3>{titleOf(r)}</h3>
              <p>
                <b>{daysWords(r.firstDay, r.lastDay)}</b> · {askedFor(r)}
              </p>
            </div>
            <Pill tone={state.tone} icon={state.icon}>
              {state.text}
            </Pill>
          </section>
          <p className="rq-quote">{r.reason}</p>
          {d.closed && <Note icon="lock-key">These days are in a closed month, so nothing can be changed. Open the month again first.</Note>}
          {r.own && r.state === 'Waiting' && <Note>This is your own request, so somebody else has to decide.</Note>}
          {d.notes.map((n) => (
            <Note key={n} tone="late">
              {n}
            </Note>
          ))}

          {d.balances.length > 0 && (
            <Section title="Balance">
              {d.balances.map((b) => (
                <div key={b.year} className="stack" style={gap(6)}>
                  <div className="row between">
                    <span>{b.left == null ? 'No balance is kept for this leave' : b.after != null && b.after < 0 ? `${days(-b.after)} more than there is` : `${days(b.after ?? 0)} left after this`}</span>
                    {b.left != null && (
                      <span className="muted sm num">
                        {num(b.left)} now{d.balances.length > 1 ? `, ${b.yearName}` : ''}
                      </span>
                    )}
                  </div>
                  {b.left != null && <Meter value={Math.max(0, b.after ?? 0)} max={Math.max(b.left, 1)} label="Left after this request" tone={(b.after ?? 0) < 0 ? 'absent' : 'leave'} />}
                </div>
              ))}
            </Section>
          )}

          {(r.kind === 'Leave' || r.kind === 'Duty') && (
            <Section title={r.department ? `Also away in ${r.department}` : 'Also away'} end={d.colleagues ? `of ${peopleWord(d.colleagues)}` : undefined}>
              {d.away.length ? (
                <ul className="rq-lines">
                  {d.away.map((a, i) => (
                    <li key={i}>
                      <b className="truncate">{a.name}</b>
                      <span className="muted sm">{daysWords(a.firstDay, a.lastDay)}</span>
                      <Tag>{a.waiting ? `${a.what}, waiting` : a.what}</Tag>
                    </li>
                  ))}
                </ul>
              ) : (
                <p className="muted">Nobody else on these days</p>
              )}
            </Section>
          )}

          <Section
            title={d.days.length > 1 ? 'These days' : 'This day'}
            end={
              me.can('time.view') && (
                <Link className="link" to={`/time/person/${r.employeeId}?month=${monthOf(r.firstDay)}`}>
                  Whole month
                </Link>
              )
            }
          >
            <ul className="rq-lines rq-days">
              {(allDays ? d.days : d.days.slice(0, 6)).map((x) => (
                <DayLine key={x.date} day={x} />
              ))}
            </ul>
            {!allDays && d.days.length > 6 && (
              <div>
                <Button size="sm" kind="quiet" onClick={() => setAllDays(true)}>
                  Show all {d.days.length} days
                </Button>
              </div>
            )}
          </Section>

          {d.levels.length > 0 && (r.state === 'Waiting' || d.levels.length > 1) && (
            <Section title="Who decides">
              <ol className="rq-levels">
                {d.levels.map((l) => (
                  <li key={l.level} data-now={l.now || undefined} data-done={l.done || undefined}>
                    <span className="rq-level num">{l.done ? <Icon name="check" size={14} /> : l.level}</span>
                    <span>{names(l.names, 4)}</span>
                    {l.now && <span className="faint sm">since {when(r.since).replace(/^(Today|Yesterday)/, (w) => w.toLowerCase())}</span>}
                  </li>
                ))}
              </ol>
            </Section>
          )}

          {(open || cancel || revoke) && (
            <div ref={noteBox}>
              <Words label={open ? 'Your note' : 'Reason'} placeholder={open ? `Needed to reject or ask. ${r.name.split(' ')[0]} can read it.` : `${r.name.split(' ')[0]} can read it.`} value={note} onChange={(v) => (setNote(v), send.reset())} options={options} error={fieldError(send.error, 'note')} />
            </div>
          )}
          {open && d.passesTo.length > 0 && <p className="muted sm">After you it goes to {names(d.passesTo, 4)}.</p>}

          <Section title="History">
            <History steps={d.steps.length && d.steps[0]!.action === 'Asked' ? d.steps : [{ action: 'Asked', by: r.name, note: null, at: r.createdAt }, ...d.steps]} />
          </Section>
        </div>
      )}
    </Drawer>
  )
}

const Section = ({ title, end, children }: { title: string; end?: ReactNode; children: ReactNode }) => (
  <section className="stack" style={gap(8)}>
    <div className="row between rq-section">
      <h4>{title}</h4>
      {end && <span className="muted sm">{end}</span>}
    </div>
    {children}
  </section>
)

function DayLine({ day: d }: { day: RequestDay }) {
  const facts = [d.late ? `${span(d.late)} late` : '', d.early ? `left ${span(d.early)} early` : '', d.work ? `${hours(d.work)} worked` : ''].filter(Boolean).join(', ')
  return (
    <li data-off={!d.counts || undefined}>
      <b className="nowrap">
        {showDay(d.date, 'weekday')} {showDay(d.date, 'short')}
      </b>
      <span className="grow muted sm">
        {!d.counts ? (d.holiday ?? 'Day off, not counted') : (d.holiday ?? (d.shift ? `Shift ${d.shift}${d.shiftStart != null && d.shiftEnd != null ? `, ${hhmm(d.shiftStart)} to ${hhmm(d.shiftEnd)}` : ''}` : d.isRest ? 'Weekly off' : 'Working day'))}
        {facts && ` · ${facts}`}
      </span>
      {d.punches.length > 0 && <span className="num sm nowrap">{d.punches.map(time).join('  ')}</span>}
    </li>
  )
}
