import { useState } from 'react'
import type { PersonDetail, PrivateDetails, PrivateInput } from '@/api/people'
import { call, useChoices, useSend } from '@/app/api'
import { useSession } from '@/app/session'
import { showDay } from '@/lib/dates'
import { Button, Checkbox, DefList, Drawer, Note, Panel } from '@/ui'
import { BasicFields, inputOf, JobFields, PrivateFields } from './PersonForm'
import { age } from './words'

const labels: [keyof PrivateDetails, string, string][] = [
  ['fatherName', "Father's or husband's name", 'fatherName'],
  ['address', 'Address', 'address'],
  ['emergencyContact', 'Emergency contact', 'emergencyContact'],
  ['pfNo', 'PF number', 'pfNo'],
  ['uan', 'UAN', 'uan'],
  ['esiNo', 'ESI number', 'esiNo'],
  ['panNo', 'PAN', 'panNo'],
  ['aadhaarLast4', 'Aadhaar number', 'aadhaar'],
  ['maritalStatus', 'Marital status', 'maritalStatus'],
  ['bloodGroup', 'Blood group', 'bloodGroup'],
]

export function Details({ detail: d }: { detail: PersonDetail }) {
  const p = d.row
  const { can } = useSession()
  const [edit, setEdit] = useState<'person' | 'private' | null>(null)
  const [shown, setShown] = useState<PrivateDetails | null>(null)
  const show = useSend<'look' | 'edit', PrivateDetails>(() => call('POST', `people/${p.id}/private/show`), { after: (out, why) => (setShown(out), why === 'edit' && setEdit('private')) })
  const years = age(p.birthDate)
  return (
    <div className="profile-grid" data-even>
      <Panel
        title="Details"
        actions={
          can('people.edit') && (
            <Button size="sm" icon="pencil-simple" onClick={() => setEdit('person')}>
              Edit
            </Button>
          )
        }
      >
        <DefList
          rows={[
            ['Name', p.name],
            ['Employee number', p.empNo],
            ['Device number', p.deviceNo],
            ['Card number', p.cardNo],
            ['Joining date', p.joinDate && showDay(p.joinDate)],
            ['Unit', p.unit],
            ['Department', p.department],
            ['Designation', p.designation],
            ['Category', p.category],
            ['Grade', p.grade],
            ['Batch', p.batch],
            ['Gender', p.gender],
            ['Birth date', p.birthDate && `${showDay(p.birthDate)}${years != null ? ` (${years} years)` : ''}`],
            ['Phone', p.phone],
            ['E-mail', p.email],
            ['Phone punches', p.mayPunchByPhone ? 'Allowed' : 'Not allowed'],
            ['Kiosk PIN', d.hasPin ? 'Set' : 'Not set'],
            ['User account', d.userName ?? 'None'],
          ]}
        />
      </Panel>
      {can('people.private') && d.filled && (
        <Panel
          title="Private details"
          sub={shown ? 'Shown until you leave this tab' : 'Hidden. Showing them is written to the history'}
          actions={
            <>
              {shown ? (
                <Button size="sm" kind="quiet" icon="eye-slash" onClick={() => setShown(null)}>
                  Hide
                </Button>
              ) : (
                <Button size="sm" kind="quiet" icon="eye" busy={show.isPending} disabled={!d.filled.length} onClick={() => show.mutate('look')}>
                  Show
                </Button>
              )}
              {can('people.edit') && (
                <Button size="sm" icon="pencil-simple" busy={show.isPending} onClick={() => (d.filled!.length ? show.mutate('edit') : setEdit('private'))}>
                  Edit
                </Button>
              )}
            </>
          }
        >
          <DefList
            rows={labels.map(([key, label, name]) => [
              label,
              shown ? (key === 'aadhaarLast4' && shown[key] ? `•••• •••• ${shown[key]}` : shown[key]) : d.filled!.includes(name) ? (
                <span className="faint" aria-label="Hidden">
                  ••••••
                </span>
              ) : null,
            ])}
          />
        </Panel>
      )}
      {edit === 'person' && <EditPerson detail={d} onClose={() => setEdit(null)} />}
      {edit === 'private' && <EditPrivate id={p.id} now={shown ?? undefined} onClose={() => (setEdit(null), setShown(null))} />}
    </div>
  )
}

function EditPerson({ detail: d, onClose }: { detail: PersonDetail; onClose: () => void }) {
  const choices = useChoices()
  const [start] = useState(() => inputOf(d))
  const [form, setForm] = useState(start)
  const send = useSend<void>(() => call('PUT', `people/${d.row.id}`, form), { areas: ['people', 'choices'], done: 'Details saved', after: onClose })
  return (
    <Drawer open title={`Edit ${d.row.name}`} width={600} dirty={JSON.stringify(form) !== JSON.stringify(start)} onClose={onClose} onSubmit={() => send.mutate()} footer={<Foot onClose={onClose} busy={send.isPending} />}>
      <div className="stack" style={{ gap: 26 }}>
        <BasicFields value={form} onChange={setForm} error={send.error} numbers />
        {form.deviceNo !== start.deviceNo && d.terminals > 0 && <Note tone="late">The terminals will know this person by the new device number. Their face is moved to it as soon as the terminals answer.</Note>}
        {form.joinDate !== start.joinDate && <Note>Days are worked out again from the earlier of the two joining dates.</Note>}
        <JobFields value={form} onChange={setForm} error={send.error} choices={choices} />
      </div>
    </Drawer>
  )
}

function EditPrivate({ id, now, onClose }: { id: number; now?: PrivateDetails; onClose: () => void }) {
  const [start] = useState<PrivateInput>(() => ({ fatherName: now?.fatherName ?? '', address: now?.address ?? '', emergencyContact: now?.emergencyContact ?? '', pfNo: now?.pfNo ?? '', esiNo: now?.esiNo ?? '', uan: now?.uan ?? '', panNo: now?.panNo ?? '', aadhaar: '', maritalStatus: now?.maritalStatus ?? null, bloodGroup: now?.bloodGroup ?? null }))
  const [form, setForm] = useState(start)
  const [forget, setForget] = useState(false)
  // nothing typed keeps the number that is there; an empty text would delete it
  const send = useSend<void>(() => call('PUT', `people/${id}/private`, { ...form, aadhaar: forget ? '' : form.aadhaar || null }), { areas: ['people'], done: 'Private details saved', after: onClose })
  return (
    <Drawer open title="Private details" sub="Only people with the right to see private details can open these." width={600} dirty={forget || JSON.stringify(form) !== JSON.stringify(start)} onClose={onClose} onSubmit={() => send.mutate()} footer={<Foot onClose={onClose} busy={send.isPending} />}>
      <div className="stack">
        <PrivateFields value={form} onChange={setForm} error={send.error} now={now} />
        {now?.aadhaarLast4 && (
          <Checkbox checked={forget} onChange={setForget}>
            Delete the stored Aadhaar number
          </Checkbox>
        )}
      </div>
    </Drawer>
  )
}

export const Foot = ({ onClose, busy, action = 'Save' }: { onClose: () => void; busy: boolean; action?: string }) => (
  <>
    <Button kind="quiet" onClick={onClose}>
      Cancel
    </Button>
    <Button kind="primary" submit busy={busy}>
      {action}
    </Button>
  </>
)
