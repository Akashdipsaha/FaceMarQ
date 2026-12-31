import { useState } from 'react'
import type { BulkCorrectionInput, BulkCorrectionResult, BulkDay } from '@/api/time'
import { call, fieldError, useSend } from '@/app/api'
import { showDay } from '@/lib/dates'
import { Button, Dialog, Note, Segmented, Skeleton } from '@/ui'
import { hours, PunchTime, ReasonField, peopleWord, symbolInfo, usePreview } from './parts.tsx'

/** Adds missing punches to many days at once, for example after a terminal was out of order. */
export function BulkFix({ days, onClose, onDone }: { days: BulkDay[]; onClose: () => void; onDone: () => void }) {
  const [mode, setMode] = useState<BulkCorrectionInput['mode']>('FromShift')
  const [inAt, setIn] = useState<number | null>(null)
  const [outAt, setOut] = useState<number | null>(null)
  const [reason, setReason] = useState('')
  const ready = mode === 'FromShift' || inAt != null || outAt != null
  const body: BulkCorrectionInput = { days, mode, inAt: mode === 'Times' ? inAt : null, outAt: mode === 'Times' ? outAt : null, reason: null, preview: true }
  const preview = usePreview<BulkCorrectionResult>('time/corrections/many', ready ? body : null)
  const save = useSend(() => call<BulkCorrectionResult>('POST', 'time/corrections/many', { ...body, reason, preview: false }), { areas: ['time'], done: (r) => (r.changed === 1 ? '1 day corrected' : `${r.changed} days corrected`), after: onDone })
  const people = new Set(days.map((d) => d.employeeId)).size
  const oneDay = new Set(days.map((d) => d.date)).size === 1
  const rows = preview.last?.rows
  const changed = preview.last?.changed ?? 0

  return (
    <Dialog
      open
      onClose={onClose}
      width={680}
      dirty={!!reason || undefined}
      title="Add missing punches"
      sub={oneDay ? `${peopleWord(people)}, ${showDay(days[0]!.date, 'full')}` : `${days.length} days of ${peopleWord(people)}`}
      onSubmit={() => changed && save.mutate()}
      footer={
        <>
          <Button kind="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button kind="primary" submit busy={save.isPending} disabled={!changed || preview.busy || !!preview.error}>
            {changed ? `Correct ${changed === 1 ? '1 day' : `${changed} days`}` : 'Correct'}
          </Button>
        </>
      }
    >
      <div className="stack">
        <Segmented
          label="Which times"
          value={mode}
          onChange={setMode}
          options={[
            { value: 'FromShift', label: 'Times of the shift' },
            { value: 'Times', label: 'The same time for all' },
          ]}
        />
        <p className="muted">Adds only what is missing: the way out where someone did not punch out, both where there is no punch at all. Complete days, days off and leave stay as they are.</p>
        {mode === 'Times' && (
          <div className="row wrap" style={{ gap: 24, alignItems: 'flex-start' }}>
            <PunchTime label="In at" value={inAt} onChange={setIn} error={fieldError(preview.error, 'inAt')} />
            <PunchTime label="Out at" value={outAt} onChange={setOut} error={fieldError(preview.error, 'outAt')} />
          </div>
        )}
        {preview.error && !preview.error.field && <Note tone="absent">{preview.error.message}</Note>}
        {ready && !preview.error && (
          <div className="time-outcome-list" data-busy={preview.busy || undefined} role="region" aria-label="What it changes" tabIndex={0}>
            {!rows ? (
              <Skeleton h={120} />
            ) : (
              <table className="time-outcome">
                <thead>
                  <tr>
                    <th>Person</th>
                    {!oneDay && <th>Day</th>}
                    <th>Added</th>
                    <th>Result</th>
                    <th>Hours</th>
                  </tr>
                </thead>
                <tbody>
                  {rows.map((r) => (
                    <tr key={`${r.employeeId}${r.date}`}>
                      <th scope="row">
                        {r.name} <span className="faint">{r.empNo}</span>
                      </th>
                      {!oneDay && <td className="nowrap">{showDay(r.date, 'short')}</td>}
                      <td className="num nowrap">{r.added.map((a) => a.slice(11, 16)).join(', ') || '–'}</td>
                      <td>{r.problem ? <span className="muted">{r.problem}</span> : `${symbolInfo(r.before ?? 'A').name} becomes ${symbolInfo(r.after ?? 'A').name.toLowerCase()}`}</td>
                      <td className="num nowrap">{r.problem ? '' : `${hours(r.workBefore)} to ${hours(r.workAfter)}`}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </div>
        )}
        <ReasonField value={reason} onChange={setReason} error={fieldError(save.error, 'reason')} options={['Terminal was out of order', 'Power cut', 'Forgot to punch', 'Worked at another place']} />
      </div>
    </Dialog>
  )
}
