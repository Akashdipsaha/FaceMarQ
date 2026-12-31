import { useState } from 'react'
import type { RequestForInput, RequestInput } from '@/api/requests'
import { call, fieldError, useChoices, useSend } from '@/app/api'
import { Button, Drawer, SelectField, Switch } from '@/ui'
import { blank, CheckLine, RequestFields, useCheck } from './form'
import { gap, PeoplePicker, useShowError } from './parts'
import { KINDS, kinds } from './words'

/** A request for somebody who cannot ask themselves. */
export function Apply({ onClose, person }: { onClose: () => void; person?: { id: number; name: string } }) {
  const lists = useChoices()
  const [who, setWho] = useState<number[]>(person ? [person.id] : [])
  const [x, set] = useState<RequestInput>(blank('Leave'))
  const [approve, setApprove] = useState(true)
  const body = (r: RequestInput): RequestForInput => ({ employeeId: who[0] ?? 0, request: r, approve })
  const check = useCheck('requests/for/check', who.length ? x : null, body)
  const send = useSend(() => call<{ id: number }>('POST', 'requests/for', body(x)), { areas: ['requests', 'time', 'me'], done: approve ? 'Approved, and the days are updated' : 'Sent for a decision', after: onClose })
  const box = useShowError(send.error)
  const error = send.error?.field ? send.error : check.error
  return (
    <Drawer
      open
      onClose={onClose}
      width={520}
      title="Request for somebody"
      sub="For people who cannot ask themselves"
      dirty={!!x.firstDay || !!x.reason}
      onSubmit={() => send.mutate()}
      footer={
        <>
          <Button kind="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button kind="primary" submit busy={send.isPending}>
            {approve ? 'Save and approve' : 'Send for a decision'}
          </Button>
        </>
      }
    >
      <div className="stack" style={gap(18)} ref={box}>
        <PeoplePicker label="Person" value={who} onChange={(v) => (setWho(v), send.reset())} known={person ? [person] : []} error={fieldError(error, 'employeeId')} />
        <SelectField label="What for" value={x.kind} onChange={(kind) => (set({ ...blank(kind, x.firstDay), lastDay: x.lastDay, reason: x.reason }), send.reset())} options={kinds.map((k) => ({ value: k, label: KINDS[k].name }))} />
        <RequestFields value={x} onChange={(v) => (set(v), send.reset())} leave={(lists?.leaveTypes ?? []).map((l) => ({ id: l.id, code: l.code ?? '', name: l.name }))} error={error} check={<CheckLine check={check} kind={x.kind} approve={approve} />} />
        <div className="stack" style={gap(6)}>
          <Switch checked={approve} onChange={(on) => (setApprove(on), send.reset())} label="Approve it now" hint="Otherwise it goes to the person who decides" />
          {fieldError(error, 'approve') && <span className="err rq-err">{fieldError(error, 'approve')}</span>}
        </div>
      </div>
    </Drawer>
  )
}
