import { useQuery } from '@tanstack/react-query'
import { useEffect, useRef, useState } from 'react'
import { Link } from 'react-router'
import type { Duplicate, NumberSuggestion, PersonInput, PrivateInput, RuleInput } from '@/api/people'
import { type ApiError, call, fieldError, useApi, useChoices, useSend } from '@/app/api'
import { useSession } from '@/app/session'
import { showDay, today } from '@/lib/dates'
import { Avatar, Button, Checkbox, Combobox, Icon, Note, Page, Panel, Steps, Switch, useUnsaved } from '@/ui'
import './people.css'
import { BasicFields, JobFields, newPerson, newPrivate, NumberFields, PrivateFields } from './PersonForm'
import { PhotoDialog } from './Photo'
import { RuleForm } from './RuleForm'
import { newRule, ruleWords, unitOptions } from './words'

const steps = ['Person', 'Unit and job', 'Working rule', 'Done']
/** Which step an error of the server belongs to. */
const stepOf = (field: string | null) => (!field ? null : ['shiftId', 'autoGroupId', 'rest', 'holidayGroupId', 'since'].includes(field) ? 2 : ['unitId', 'empNo', 'deviceNo', 'cardNo', 'joinDate', 'departmentId', 'designationId', 'gradeId', 'batchId', 'categoryId'].includes(field) ? 1 : 0)

/** A short guided form. Nothing is saved before the last step. */
export default function AddPerson() {
  const { can } = useSession()
  const choices = useChoices()
  const [step, setStep] = useState(0)
  const [person, setPerson] = useState<PersonInput>({ ...newPerson, joinDate: today() })
  const [secret, setSecret] = useState<PrivateInput>(newPrivate)
  const [withPrivate, setWithPrivate] = useState(false)
  const [unitId, setUnit] = useState<number | null>(null)
  const [rule, setRule] = useState<RuleInput>(newRule)
  const [send, setSend] = useState(true)
  const [missing, setMissing] = useState<Record<string, string>>({})
  const [done, setDone] = useState<{ id: number; name: string } | null>(null)
  const [photo, setPhoto] = useState(false)
  const top = useRef<HTMLDivElement>(null)
  const [typed, setTyped] = useState(false)
  useUnsaved(typed && !done)

  // whoever sees one unit only does not have to choose it
  useEffect(() => {
    if (unitId == null && choices?.units.length === 1) setUnit(choices.units[0]!.id)
  }, [choices, unitId])

  const next = useApi<NumberSuggestion>(unitId == null || done ? null : 'people/new', { unitId: unitId ?? '' }, { keep: false }).data
  const suggested = useRef<NumberSuggestion | null>(null)
  useEffect(() => {
    if (!next) return
    // a number the user typed is kept; an older suggestion follows the unit
    setPerson((p) => ({ ...p, empNo: !p.empNo || p.empNo === suggested.current?.empNo ? next.empNo : p.empNo, deviceNo: p.deviceNo == null || p.deviceNo === suggested.current?.deviceNo ? next.deviceNo : p.deviceNo }))
    suggested.current = next
  }, [next])

  const aadhaar = withPrivate && (secret.aadhaar ?? '').replace(/\D/g, '').length === 12 ? secret.aadhaar : null
  const look = usePause({ id: null, empNo: person.empNo, deviceNo: person.deviceNo, cardNo: person.cardNo, phone: person.phone, aadhaar, name: person.name, birthDate: person.birthDate }, 400)
  // half typed numbers are refused by the server; that is no reason to bother anyone yet
  const found = useQuery({ queryKey: ['people', 'duplicates', look], enabled: !done && !!(look.name || look.empNo), retry: false, queryFn: () => call<Duplicate[]>('POST', 'people/duplicates', look).catch(() => []) }).data

  const add = useSend<void, { id: number }>(() => call('POST', 'people', { person, unitId, rule, private: withPrivate ? { ...secret, aadhaar: secret.aadhaar || null } : null, sendToTerminals: send }), {
    areas: ['people', 'choices'],
    after: (r) => {
      setDone({ id: r.id, name: person.name ?? '' })
      setStep(3)
    },
  })
  useEffect(() => {
    const at = stepOf(add.error?.field ?? null)
    if (at != null) setStep(at)
  }, [add.error])
  useEffect(() => {
    if (step) top.current?.scrollIntoView({ block: 'nearest' })
  }, [step])

  const wrong = (field: string) => missing[field] ?? fieldError(add.error, field)
  const error = (Object.keys(missing).length ? { field: Object.keys(missing)[0]!, message: Object.values(missing)[0]! } : add.error) as ApiError | null
  const forward = () => {
    const m: Record<string, string> = {}
    if (step === 0 && !person.name?.trim()) m.name = 'Write the name.'
    if (step === 1) {
      if (unitId == null) m.unitId = 'Choose the unit.'
      else if (!person.empNo?.trim()) m.empNo = 'Write the employee number.'
      else if (!person.joinDate) m.joinDate = 'Choose the first day of work.'
    }
    if (step === 2 && rule.mode === 'Fixed' && !rule.shiftId) m.shiftId = 'Choose the shift.'
    if (step === 2 && rule.mode === 'Auto' && !rule.autoGroupId) m.autoGroupId = 'Choose the group of shifts.'
    setMissing(m)
    const stops = found?.some((d) => d.stops && stepOf(d.field) === step)
    if (Object.keys(m).length || stops) return
    if (step === 2) add.mutate()
    else setStep(step + 1)
  }
  const change = <T,>(set: (v: T) => void) => (v: T) => {
    setMissing({})
    if (add.error) add.reset()
    set(v)
  }
  const again = () => {
    setPerson({ ...newPerson, joinDate: person.joinDate, departmentId: person.departmentId, designationId: person.designationId, gradeId: person.gradeId, batchId: person.batchId, categoryId: person.categoryId })
    setSecret(newPrivate)
    suggested.current = null
    add.reset()
    setDone(null)
    setTyped(false)
    setStep(0)
  }

  return (
    <Page title="Add a person" back={{ to: '/people', label: 'People' }}>
      <div className="stack guided" ref={top} style={{ gap: 20 }}>
        <Steps steps={steps} at={step} />
        {step < 3 ? (
          <form
            onInput={() => setTyped(true)}
            onSubmit={(e) => {
              e.preventDefault()
              forward()
            }}
          >
            <Panel
              title={['Who is it?', 'Where do they work?', 'When do they work?'][step]}
              sub={step === 2 ? `Applies from the joining date, ${showDay(person.joinDate)}. You can change it from any later date.` : undefined}
              foot={
                <>
                  {step ? (
                    <Button kind="quiet" icon="arrow-left" onClick={() => setStep(step - 1)}>
                      Back
                    </Button>
                  ) : (
                    <Button kind="quiet" to="/people">
                      Cancel
                    </Button>
                  )}
                  <Button kind="primary" submit busy={add.isPending}>
                    {step === 2 ? `Add ${person.name?.trim() || 'person'}` : 'Continue'}
                  </Button>
                </>
              }
            >
              {step === 0 && (
                <div className="stack" style={{ gap: 20 }}>
                  <BasicFields value={person} onChange={change(setPerson)} error={error} found={found} />
                  {can('people.private') && (
                    <>
                      <Switch label="Add private details now" hint="PF, ESI, PAN, Aadhaar, address and family. They can follow later" checked={withPrivate} onChange={setWithPrivate} />
                      {withPrivate && <PrivateFields value={secret} onChange={change(setSecret)} error={add.error} found={found} />}
                    </>
                  )}
                </div>
              )}
              {step === 1 && (
                <div className="stack" style={{ gap: 20 }}>
                  <Combobox label="Unit" placeholder="Choose the unit" value={unitId} onChange={change(setUnit)} options={unitOptions(choices?.units)} error={wrong('unitId')} />
                  {unitId != null && (
                    <>
                      <div className="fields">
                        <NumberFields value={person} onChange={change(setPerson)} error={error} found={found} />
                      </div>
                      <JobFields value={person} onChange={change(setPerson)} error={add.error} choices={choices} />
                    </>
                  )}
                </div>
              )}
              {step === 2 && (
                <div className="stack" style={{ gap: 22 }}>
                  <RuleForm value={rule} onChange={change(setRule)} error={error} choices={choices} />
                  {next && next.terminals > 0 ? (
                    <Checkbox checked={send} onChange={setSend}>
                      Send to {next.terminals === 1 ? 'the terminal' : `the ${next.terminals} terminals`} of the unit
                    </Checkbox>
                  ) : (
                    next && <Note tone="late">This unit has no terminal yet, so there is nowhere to punch. The person can still be added.</Note>
                  )}
                </div>
              )}
            </Panel>
          </form>
        ) : (
          done && (
            <Panel>
              <div className="row" style={{ gap: 14 }}>
                <Avatar name={done.name} size={56} />
                <div>
                  <h2>{done.name} is added</h2>
                  <p className="muted">{ruleWords(rule, choices)}</p>
                </div>
              </div>
              <div className="next-steps">
                <NextLink to={`/people/${done.id}?tab=faces`} icon="user-focus" title="Enrol the face" text="Without it, terminals cannot recognise them" />
                <button type="button" onClick={() => setPhoto(true)}>
                  <Icon name="camera" size={22} />
                  <span>
                    <b>Add a photo</b>
                    <small>For lists and the profile</small>
                  </span>
                  <Icon name="caret-right" size={16} />
                </button>
                <NextLink to={`/people/${done.id}?tab=documents`} icon="file-text" title="Enter documents" text="Medical check, police verification, safety training" />
                <NextLink to={`/people/${done.id}`} icon="user" title="Open the profile" text="Everything about this person" />
                <button type="button" onClick={again}>
                  <Icon name="user-plus" size={22} />
                  <span>
                    <b>Add another person</b>
                    <small>Unit, department and working rule are kept</small>
                  </span>
                  <Icon name="caret-right" size={16} />
                </button>
              </div>
            </Panel>
          )
        )}
      </div>
      {photo && done && <PhotoDialog id={done.id} name={done.name} photo={null} onClose={() => setPhoto(false)} />}
    </Page>
  )
}

function NextLink({ to, icon, title, text }: { to: string; icon: 'user-focus' | 'file-text' | 'user'; title: string; text: string }) {
  return (
    <Link to={to}>
      <Icon name={icon} size={22} />
      <span>
        <b>{title}</b>
        <small>{text}</small>
      </span>
      <Icon name="caret-right" size={16} />
    </Link>
  )
}

/** The value, once it has not changed for a moment. */
function usePause<T>(value: T, ms: number): T {
  const text = JSON.stringify(value)
  const [calm, setCalm] = useState(value)
  useEffect(() => {
    const t = window.setTimeout(() => setCalm(JSON.parse(text) as T), ms)
    return () => window.clearTimeout(t)
  }, [text, ms])
  return calm
}
