import type { Duplicate, Gender, PersonDetail, PersonInput, PrivateDetails, PrivateInput } from '@/api/people'
import type { Choices } from '@/api/platform'
import { type ApiError, fieldError } from '@/app/api'
import { addDays, today } from '@/lib/dates'
import { Combobox, DateField, NumberField, SelectField, Switch, TextArea, TextField } from '@/ui'
import { itemOptions } from './words'

export const newPerson: PersonInput = { empNo: '', deviceNo: null, cardNo: '', name: '', gender: null, birthDate: null, joinDate: null, email: '', phone: '', departmentId: null, designationId: null, gradeId: null, batchId: null, categoryId: null, mayPunchByPhone: false }
export const inputOf = (d: PersonDetail): PersonInput => ({
  empNo: d.row.empNo, deviceNo: d.row.deviceNo, cardNo: d.row.cardNo ?? '', name: d.row.name, gender: d.row.gender, birthDate: d.row.birthDate, joinDate: d.row.joinDate, email: d.row.email ?? '', phone: d.row.phone ?? '',
  departmentId: d.departmentId, designationId: d.designationId, gradeId: d.gradeId, batchId: d.batchId, categoryId: d.categoryId, mayPunchByPhone: d.row.mayPunchByPhone,
})
export const newPrivate: PrivateInput = { fatherName: '', address: '', emergencyContact: '', pfNo: '', esiNo: '', uan: '', panNo: '', aadhaar: '', maritalStatus: null, bloodGroup: null }

/** What the server found: a stop is an error, a likely double only a hint. */
export function doubt(found: Duplicate[] | undefined, field: string) {
  const d = found?.find((x) => x.field === field)
  return d ? (d.stops ? { error: d.message } : { hint: <span style={{ color: 'var(--late-ink)' }}>{d.message} Check that it is not the same person.</span> }) : {}
}

type Props = { value: PersonInput; onChange: (p: PersonInput) => void; error?: ApiError | null; found?: Duplicate[] }

export function BasicFields({ value: v, onChange, error, found, numbers }: Props & { numbers?: boolean }) {
  const set = (patch: Partial<PersonInput>) => onChange({ ...v, ...patch })
  const note = (field: string, hint?: string) => ({ hint, ...doubt(found, field), ...(fieldError(error, field) ? { error: fieldError(error, field) } : {}) })
  return (
    <div className="fields">
      <TextField className="full" label="Name" autoFocus autoComplete="off" value={v.name ?? ''} onChange={(name) => set({ name })} {...note('name')} />
      {numbers && <NumberFields value={v} onChange={onChange} error={error} found={found} />}
      <SelectField<Gender> label="Gender" optional placeholder="Not given" value={v.gender} onChange={(gender) => set({ gender })} options={[{ value: 'Male', label: 'Male' }, { value: 'Female', label: 'Female' }, { value: 'Other', label: 'Other' }]} {...note('gender')} />
      <DateField label="Birth date" optional value={v.birthDate} onChange={(birthDate) => set({ birthDate })} max={today()} {...note('birthDate', 'For birthdays and retirement')} />
      <TextField label="Phone" optional inputMode="tel" autoComplete="off" value={v.phone ?? ''} onChange={(phone) => set({ phone })} {...note('phone')} />
      <TextField label="E-mail" optional type="email" autoComplete="off" value={v.email ?? ''} onChange={(email) => set({ email })} {...note('email')} />
    </div>
  )
}

export function NumberFields({ value: v, onChange, error, found }: Props) {
  const set = (patch: Partial<PersonInput>) => onChange({ ...v, ...patch })
  const note = (field: string, hint?: string) => ({ hint, ...doubt(found, field), ...(fieldError(error, field) ? { error: fieldError(error, field) } : {}) })
  return (
    <>
      <TextField label="Employee number" autoComplete="off" value={v.empNo ?? ''} onChange={(empNo) => set({ empNo })} {...note('empNo')} />
      <NumberField label="Device number" value={v.deviceNo} onChange={(deviceNo) => set({ deviceNo })} {...note('deviceNo', 'Terminals know the person by it')} />
      <TextField label="Card number" optional autoComplete="off" value={v.cardNo ?? ''} onChange={(cardNo) => set({ cardNo })} {...note('cardNo')} />
      <DateField label="Joining date" value={v.joinDate} onChange={(joinDate) => set({ joinDate })} max={addDays(today(), 366)} {...note('joinDate')} />
    </>
  )
}

export function JobFields({ value: v, onChange, error, choices: c }: Props & { choices?: Choices }) {
  const lists = [
    ['departmentId', 'Department', c?.departments],
    ['designationId', 'Designation', c?.designations],
    ['categoryId', 'Category', c?.categories],
    ['gradeId', 'Grade', c?.grades],
    ['batchId', 'Batch', c?.batches],
  ] as const
  return (
    <div className="fields">
      {lists.map(([key, label, list]) => (
        <Combobox key={key} label={label} optional clearable placeholder="Not set" options={itemOptions(list)} value={v[key]} onChange={(x) => onChange({ ...v, [key]: x })} error={fieldError(error, key)} />
      ))}
      <div className="full">
        <Switch label="May punch with their phone" hint="Only inside the areas set up for it, with a photo" checked={v.mayPunchByPhone} onChange={(mayPunchByPhone) => onChange({ ...v, mayPunchByPhone })} />
      </div>
    </div>
  )
}

export const marital = ['Single', 'Married', 'Widowed', 'Divorced']
export const blood = ['A+', 'A-', 'B+', 'B-', 'AB+', 'AB-', 'O+', 'O-']
const pick = (list: string[]) => [{ value: '', label: 'Not given' }, ...list.map((v) => ({ value: v, label: v }))]

export function PrivateFields({ value: v, onChange, error, now, found }: { value: PrivateInput; onChange: (p: PrivateInput) => void; error?: ApiError | null; now?: PrivateDetails; found?: Duplicate[] }) {
  const text = (key: keyof PrivateInput) => ({ optional: true, autoComplete: 'off', value: v[key] ?? '', onChange: (x: string) => onChange({ ...v, [key]: x }), error: fieldError(error, key) })
  return (
    <div className="fields">
      <TextField label="Father's or husband's name" {...text('fatherName')} />
      <TextField label="Emergency contact" hint="Name and phone" {...text('emergencyContact')} />
      <TextArea className="full" label="Address" rows={2} {...text('address')} />
      <TextField label="PF number" {...text('pfNo')} />
      <TextField label="UAN" hint="12 digits" inputMode="numeric" {...text('uan')} />
      <TextField label="ESI number" {...text('esiNo')} />
      <TextField label="PAN" hint="Such as ABCDE1234F" {...text('panNo')} />
      <TextField label="Aadhaar number" inputMode="numeric" placeholder={now?.aadhaarLast4 ? `Ends with ${now.aadhaarLast4}` : undefined} {...text('aadhaar')} hint={now?.aadhaarLast4 ? 'Leave empty to keep it. Only the last four digits are stored' : 'Only the last four digits are stored'} error={fieldError(error, 'aadhaar') ?? doubt(found, 'aadhaar').error} />
      <SelectField label="Marital status" optional value={v.maritalStatus ?? ''} onChange={(x) => onChange({ ...v, maritalStatus: x || null })} options={pick(marital)} error={fieldError(error, 'maritalStatus')} />
      <SelectField label="Blood group" optional value={v.bloodGroup ?? ''} onChange={(x) => onChange({ ...v, bloodGroup: x || null })} options={pick(blood)} error={fieldError(error, 'bloodGroup')} />
    </div>
  )
}
