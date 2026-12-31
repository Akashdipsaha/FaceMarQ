import { type ReactNode, useState } from 'react'
import type { MyDay, MyLeave, MyRequest, MyRequestsPage, RequestInput, RequestKind } from '@/api/requests'
import { call, fieldError, refresh, useApi, useSend } from '@/app/api'
import { useLive } from '@/app/live'
import { type Day, today } from '@/lib/dates'
import { Button, confirm, Dialog, Drawer, Empty, Icon, Meter, Note, Page, Panel, Pill, toast } from '@/ui'
import { blank, CheckLine, DayInfo, KindTiles, RequestFields, useCheck } from '../requests/form'
import { gap, History, Loading, useAddress, usePages, useShowError, Words } from '../requests/parts'
import { days, daysWords, isNight, KINDS, kinds, minutesOf, names, num, stateWords, time, when } from '../requests/words'
import './me.css'

const titleOf = (r: MyRequest) => (r.kind === 'Leave' ? (r.leaveType ?? 'Leave') : KINDS[r.kind].name)
const detailOf = (r: MyRequest) =>
  r.kind === 'MissedPunch'
    ? [r.inAt && `in ${time(r.inAt)}`, r.outAt && `out ${time(r.outAt)}`].filter(Boolean).join(', ')
    : r.kind === 'ShiftChange'
      ? (r.shift ?? '')
      : r.kind === 'LateOrEarly'
        ? 'to be excused'
        : days(r.days)

/** What happens now, in words. */
function nextWords(r: MyRequest): ReactNode {
  const last = r.steps.at(-1)
  if (r.state === 'SentBack') return last?.note ? `Asks: ${last.note}` : 'Has a question for you'
  if (r.cancelAsked) return `${names(r.waitsFor) || 'Your HR office'} decides if it is cancelled`
  if (r.state === 'Waiting') return `Waits for ${names(r.waitsFor) || 'your HR office'}`
  if (r.state === 'Rejected' && last?.note) return last.note
  return last?.by && r.state !== 'Withdrawn' ? `By ${last.by}, ${when(last.at)}` : last ? when(last.at) : null
}

export default function MyRequests() {
  const a = useAddress()
  const list = usePages<MyRequestsPage>('me/requests', {}, 20)
  const { first } = list
  const kind = kinds.find((k) => k === a.get('new')) as RequestKind | undefined
  const day = /^\d{4}-\d{2}-\d{2}$/.test(a.get('day') ?? '') ? a.get('day')! : null
  const open = list.rows?.find((r) => r.id === Number(a.get('id')))
  const [edit, setEdit] = useState<MyRequest | null>(null)
  useLive('alert', () => void refresh('me'))
  const kept = first?.leave.filter((l) => l.given != null) ?? []
  return (
    <Page title="My requests">
      {!!first?.toDecide && (
        <Note
          icon="tray"
          action={
            <Button size="sm" kind="tint" to="/me/decide">
              Open
            </Button>
          }
        >
          {first.toDecide === 1 ? '1 request waits for your decision.' : `${first.toDecide} requests wait for your decision.`}
        </Note>
      )}
      <Panel title="What do you need?">
        <KindTiles onPick={(k) => a.set({ new: k, day: null })} />
      </Panel>
      <div className="split me-split">
        <Panel title="Asked for" flush>
          {list.error && <div className="me-pad"><Note tone="absent" action={<Button size="sm" onClick={list.again}>Try again</Button>}>{list.error.message}</Note></div>}
          {list.loading && <div className="me-pad"><Loading rows={4} h={56} /></div>}
          <ul className="me-list">
            {list.rows?.map((r) => {
              const s = stateWords(r.state, r.cancelAsked)
              return (
                <li key={r.id}>
                  <button type="button" onClick={() => a.set({ id: r.id })}>
                    <span className="rq-badge" data-tone={KINDS[r.kind].tone}>
                      <Icon name={KINDS[r.kind].icon} size={21} fill />
                    </span>
                    <span className="me-what">
                      <b>{titleOf(r)}</b>
                      <span>
                        {daysWords(r.firstDay, r.lastDay)} · {detailOf(r)}
                      </span>
                      <small>{nextWords(r)}</small>
                    </span>
                    <Pill tone={s.tone} icon={s.icon}>
                      {s.text}
                    </Pill>
                  </button>
                </li>
              )
            })}
          </ul>
          {list.rows && !list.rows.length && (
            <Empty icon="paper-plane-tilt" title="Nothing asked for yet">
              Choose above what you need. You see here what becomes of it.
            </Empty>
          )}
          {!list.complete && !list.loading && !list.error && (
            <div className="rq-more">
              <Button kind="quiet" onClick={list.more}>
                Show older ones
              </Button>
            </div>
          )}
        </Panel>
        <Panel title="Leave left" sub={first ? `In ${first.yearName}` : ' '}>
          {!first && !list.error && <Loading rows={3} h={40} />}
          <div className="stack" style={gap(16)}>
            {kept.map((l) => (
              <LeaveLeft key={l.typeId} leave={l} />
            ))}
            {first && !kept.length && <p className="muted">No balances are kept. Just ask for what you need.</p>}
          </div>
        </Panel>
      </div>
      {kind && first && <Ask key={kind} kind={kind} day={day} leave={first.leave} onClose={() => a.set({ new: null, day: null })} />}
      {edit && first && <Ask kind={edit.kind} day={null} leave={first.leave} existing={edit} onClose={() => setEdit(null)} />}
      {open && !edit && <One request={open} onClose={() => a.set({ id: null })} onEdit={() => (a.set({ id: null }), setEdit(open))} />}
    </Page>
  )
}

function LeaveLeft({ leave: l }: { leave: MyLeave }) {
  return (
    <div className="stack" style={gap(5)}>
      <div className="row between">
        <span>{l.name}</span>
        <span className="num">
          <b>{num(l.left)}</b> <span className="faint sm">of {num(l.given)}</span>
        </span>
      </div>
      <Meter value={Math.max(0, l.left ?? 0)} max={Math.max(1, l.given ?? 0)} label={`${l.name} left`} tone={(l.left ?? 0) < 0 ? 'absent' : 'leave'} />
      {l.waiting > 0 && <small className="muted">{days(l.waiting)} asked for, not decided</small>}
    </div>
  )
}

/** The form for one request: new, or an answer to a question. */
function Ask({ kind, day, leave, existing, onClose }: { kind: RequestKind; day: Day | null; leave: MyLeave[]; existing?: MyRequest; onClose: () => void }) {
  const [x, set] = useState<RequestInput>(() =>
    existing
      ? { kind, firstDay: existing.firstDay, lastDay: existing.lastDay, halfDay: existing.halfDay, leaveTypeId: existing.leaveTypeId, shiftId: existing.shiftId, reason: existing.reason, inAt: existing.inAt ? minutesOf(existing.firstDay, existing.inAt) : null, outAt: existing.outAt ? minutesOf(existing.firstDay, existing.outAt) : null }
      : blank(kind, day ?? (kind === 'MissedPunch' || kind === 'LateOrEarly' ? today() : null)),
  )
  const [start] = useState(() => JSON.stringify(x))
  const check = useCheck(`me/requests/check${existing ? `?existing=${existing.id}` : ''}`, x)
  const known = useApi<MyDay>(kind === 'MissedPunch' && x.firstDay ? `me/days/${x.firstDay}` : null).data
  const send = useSend(() => (existing ? call('PUT', `me/requests/${existing.id}`, x) : call('POST', 'me/requests', x)), {
    areas: ['me', 'requests'],
    after: () => {
      toast.ok(existing ? 'Sent again' : `Sent${check.data?.waitsFor.length ? ` to ${names(check.data.waitsFor)}` : ''}`)
      onClose()
    },
  })
  const box = useShowError(send.error)
  const question = existing?.state === 'SentBack' ? existing.steps.at(-1) : undefined
  return (
    <Drawer
      open
      onClose={onClose}
      width={480}
      dirty={JSON.stringify(x) !== start}
      lead={
        <span className="rq-badge" data-tone={KINDS[kind].tone}>
          <Icon name={KINDS[kind].icon} size={22} fill />
        </span>
      }
      title={KINDS[kind].ask}
      sub={existing ? 'Change it, and send it again' : KINDS[kind].help}
      onSubmit={() => send.mutate()}
      footer={
        <>
          <Button kind="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button kind="primary" submit icon="paper-plane-tilt" busy={send.isPending}>
            Send
          </Button>
        </>
      }
    >
      <div className="stack" style={gap(18)} ref={box}>
        {question?.note && (
          <Note tone="miss" icon="question">
            <b>{question.by}:</b> {question.note}
          </Note>
        )}
        <RequestFields
          autoFocus
          value={x}
          onChange={(v) => (set(v), send.reset())}
          leave={leave.map((l) => ({ id: l.typeId, code: l.paid ? 'Paid' : 'Not paid', name: l.name, left: l.left }))}
          error={send.error?.field ? send.error : check.error}
          check={<CheckLine check={check} kind={kind} />}
          day={known ? { info: <DayInfo shift={known.shift} start={known.shiftStart} end={known.shiftEnd} timed={known.timed} punches={known.punches.map((p) => p.at)} />, night: isNight(known.shiftStart, known.shiftEnd) } : null}
        />
      </div>
    </Drawer>
  )
}

function One({ request: r, onClose, onEdit }: { request: MyRequest; onClose: () => void; onEdit: () => void }) {
  const s = stateWords(r.state, r.cancelAsked)
  const [cancelling, setCancelling] = useState(false)
  const withdraw = useSend(() => call('POST', `me/requests/${r.id}/withdraw`), { areas: ['me', 'requests'], done: 'Withdrawn', after: onClose })
  return (
    <Drawer
      open
      onClose={onClose}
      width={460}
      lead={
        <span className="rq-badge" data-tone={KINDS[r.kind].tone}>
          <Icon name={KINDS[r.kind].icon} size={22} fill />
        </span>
      }
      title={titleOf(r)}
      sub={`${daysWords(r.firstDay, r.lastDay)} · ${detailOf(r)}`}
      footer={
        r.mayWithdraw ? (
          <>
            <Button
              kind="danger-quiet"
              busy={withdraw.isPending}
              onClick={async () => {
                if (await confirm({ title: 'Withdraw this request?', body: 'Nobody decides on it then. You can always make a new one.', action: 'Withdraw', danger: true })) withdraw.mutate()
              }}
            >
              Withdraw
            </Button>
            {r.mayAnswer && (
              <Button kind={r.state === 'SentBack' ? 'primary' : 'secondary'} icon={r.state === 'SentBack' ? 'arrow-bend-up-left' : 'pencil-simple'} onClick={onEdit}>
                {r.state === 'SentBack' ? 'Answer' : 'Change'}
              </Button>
            )}
          </>
        ) : r.mayAskCancel ? (
          <Button icon="arrow-counter-clockwise" onClick={() => setCancelling(true)}>
            I no longer need it
          </Button>
        ) : undefined
      }
    >
      <div className="stack" style={gap(22)}>
        <div className="stack" style={gap(8)}>
          <div>
            <Pill tone={s.tone} icon={s.icon}>
              {s.text}
            </Pill>
          </div>
          <p>{nextWords(r)}</p>
        </div>
        <p className="rq-quote">{r.reason}</p>
        <History steps={r.steps.length && r.steps[0]!.action === 'Asked' ? r.steps : [{ action: 'Asked', by: null, note: null, at: r.createdAt }, ...r.steps]} />
      </div>
      {cancelling && <CancelDialog id={r.id} onClose={() => setCancelling(false)} onDone={onClose} />}
    </Drawer>
  )
}

function CancelDialog({ id, onClose, onDone }: { id: number; onClose: () => void; onDone: () => void }) {
  const [note, setNote] = useState('')
  const send = useSend(() => call('POST', `me/requests/${id}/cancel`, { note }), { areas: ['me', 'requests'], done: 'Sent. It stays approved until somebody agrees.', after: onDone })
  return (
    <Dialog
      open
      title="Cancel what was approved?"
      sub="It stays approved until the person who decides agrees."
      onClose={onClose}
      onSubmit={() => send.mutate()}
      footer={
        <>
          <Button kind="quiet" onClick={onClose}>
            Back
          </Button>
          <Button kind="primary" submit busy={send.isPending}>
            Ask to cancel
          </Button>
        </>
      }
    >
      <Words label="Reason" value={note} onChange={(v) => (setNote(v), send.reset())} options={['Plans have changed', 'I come to work after all', 'Entered by mistake']} error={fieldError(send.error, 'note')} autoFocus />
    </Dialog>
  )
}
