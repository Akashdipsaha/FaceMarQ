import { type ReactNode, useMemo, useState } from 'react'
import type { Counted, SettingRow, SettingsSaved } from '@/api/setup'
import { call, fieldError, useApi, useSend } from '@/app/api'
import { showDay, today } from '@/lib/dates'
import { Button, DateField, Dialog, IconButton, Note, NumberField, Page, Panel, SelectField, Skeleton, Switch, Tabs, TextArea, TextField, count, useUnsaved } from '@/ui'
import { SqlServer } from '../bridge/Connection.tsx'
import { many, useAddress } from './parts.tsx'

const SQL = 'SQL Server'

/** Names for the choices the server knows only by key. */
const OPTIONS: Record<string, string> = { ByHoursMode: 'Fits how the hours are counted', AfterShift: 'Time after the shift', BeforeAndAfter: 'Time before and after the shift' }
/** What a value means, where the number alone does not say it. */
const minutes = (n: number) => (n < 60 ? '' : `${Math.floor(n / 60)} h${n % 60 ? ` ${n % 60} min` : ''}`)

const same = (a: unknown, b: unknown) => (a ?? '') === (b ?? '')

export default function Settings() {
  const a = useAddress()
  const { data, error } = useApi<SettingRow[]>('setup/settings')
  const groups = useMemo(() => data ? [...new Set(data.map((s) => s.group)), SQL] : [], [data])
  const group = groups.find((g) => g === a.get('group')) ?? groups[0]
  const [edits, setEdits] = useState<Record<string, unknown>>({})
  const [again, setAgain] = useState(false)
  const [mail, setMail] = useState(false)
  const [typed, setTyped] = useState(false)
  // a value typed back to what is stored is no change
  const changed = Object.keys(edits).filter((k) => {
    const s = data?.find((x) => x.key === k)
    return s && (s.type === 'Secret' ? edits[k] === null || edits[k] !== '' : !same(edits[k] === null ? s.default : edits[k], s.value))
  })
  // the connection has a form and a button of its own, which another tab takes away
  useUnsaved(changed.length > 0 || typed, typed ? 'group' : 'tab')
  const save = useSend(() => call<SettingsSaved>('PUT', 'setup/settings', { values: Object.fromEntries(changed.map((k) => [k, edits[k] === undefined ? null : edits[k]])) }), {
    areas: ['setup', 'auth/state'],
    done: (r) => (r.needsRestart ? 'Saved. The time zone counts after the server was restarted.' : `${many(r.changed, 'setting')} saved`),
    after: (r) => {
      setEdits({})
      if (r.daysChange) setAgain(true)
    },
  })
  const failed = changed.find((k) => fieldError(save.error, k))
  const set = (key: string, value: unknown) => {
    if (save.error) save.reset()
    setEdits((e) => ({ ...e, [key]: value }))
  }
  const rows = data?.filter((s) => s.group === group)
  return (
    <Page title="Settings" lead="They count for the whole company. A blue mark shows what differs from the default.">
      {error && !data ? (
        <Note tone="absent">{error.message}</Note>
      ) : (
        <>
          {data ? <Tabs label="Settings" value={group!} onChange={(g) => a.set({ group: g === groups[0] ? null : g })} tabs={groups.map((g) => ({ value: g, label: g, count: data.filter((s) => s.group === g && s.changed).length || undefined }))} /> : <Skeleton h={44} r={10} />}
          {group === SQL ? <SqlServer onTyped={setTyped} /> : <Panel
            flush
            title={group ?? 'Settings'}
            sub={group === 'Working time' ? 'Shifts, days off and late rules of a person are set elsewhere: under Time, Shifts, and with each person' : undefined}
            actions={
              group === 'E-mail' ? (
                <Button size="sm" icon="paper-plane-tilt" onClick={() => setMail(true)}>
                  Send a test
                </Button>
              ) : group === 'Working time' ? (
                <Button size="sm" icon="arrows-clockwise" onClick={() => setAgain(true)}>
                  Work out again
                </Button>
              ) : undefined
            }
          >
            {rows
              ? rows.map((s) => <Row key={s.key} s={s} edit={edits[s.key]} touched={s.key in edits} error={fieldError(save.error, s.key)} set={(v) => set(s.key, v)} />)
              : Array.from({ length: 6 }, (_, i) => (
                  <div key={i} className="st-setting">
                    <Skeleton h={40} r={8} />
                  </div>
                ))}
          </Panel>}
          <div className="st-save" data-on={changed.length > 0} aria-live="polite">
            <span>{failed ? `Please check "${data!.find((s) => s.key === failed)!.label}"` : `${many(Math.max(1, changed.length), 'change')} ${group === SQL ? 'on another tab ' : ''}not saved`}</span>
            <Button onClick={() => (setEdits({}), save.reset())}>Undo</Button>
            <Button kind="primary" busy={save.isPending} onClick={() => save.mutate()}>
              Save
            </Button>
          </div>
        </>
      )}
      {again && <Again onClose={() => setAgain(false)} />}
      {mail && <Test unsaved={changed.some((k) => k.startsWith('mail.'))} onClose={() => setMail(false)} />}
    </Page>
  )
}

function Row({ s, edit, touched, error, set }: { s: SettingRow; edit: unknown; touched: boolean; error?: string; set: (v: unknown) => void }) {
  const value = touched ? (edit === null ? s.default : edit) : s.value
  const differs = s.type === 'Secret' ? (touched ? edit !== null && edit !== '' : s.changed) : !same(value, s.default)
  const label = { 'aria-label': s.label }
  const more = s.type === 'Number' && s.unit === 'minutes' && typeof value === 'number' ? minutes(value) : ''
  const normal =
    s.type === 'Secret'
      ? ''
      : s.type === 'YesNo'
        ? `Default: ${s.default ? 'on' : 'off'}`
        : s.type === 'Choice'
          ? `Default: ${OPTIONS[String(s.default)] ?? s.default}`
          : s.default == null || s.default === ''
            ? ''
            : `Default: ${s.type === 'Number' ? count(s.default as number) : s.default}${s.unit ? ` ${s.unit}` : ''}`
  let input: ReactNode
  if (s.type === 'YesNo') input = <Switch label={value ? 'On' : 'Off'} checked={value === true} onChange={set} />
  else if (s.type === 'Number')
    input = (
      <div className="st-number">
        <NumberField {...label} suffix={s.unit ?? undefined} value={value as number | null} onChange={set} error={error} hint={more || undefined} />
      </div>
    )
  else if (s.type === 'Choice') input = <SelectField {...label} value={value as string} onChange={set} options={(s.options ?? []).map((o) => ({ value: o, label: OPTIONS[o] ?? o }))} error={error} />
  else if (s.type === 'Secret') input = <TextField {...label} type="password" autoComplete="new-password" placeholder={s.changed && !(touched && edit === null) ? 'Stored. Type to replace it' : 'Not set'} value={touched ? String(edit ?? '') : ''} onChange={set} error={error} />
  else if (s.type === 'Emails') input = <TextArea {...label} rows={3} value={String(value ?? '')} onChange={set} error={error} />
  else input = <TextField {...label} value={String(value ?? '')} onChange={set} error={error} />
  return (
    <div className="st-setting" data-changed={differs}>
      <div>
        <b>{s.label}</b>
        {s.help && <small>{s.help}</small>}
        {normal && <small>{normal}</small>}
      </div>
      <div>{input}</div>
      <div>{differs && <IconButton icon="arrow-counter-clockwise" size="sm" label={s.type === 'Secret' ? 'Delete the stored one' : 'Back to the default'} onClick={() => set(null)} />}</div>
    </div>
  )
}

/** Changed rules count for new days by themselves. The past is worked out again only when somebody wants it. */
function Again({ onClose }: { onClose: () => void }) {
  const [from, setFrom] = useState<string | null>(`${today().slice(0, 7)}-01`)
  const go = useSend(() => call<Counted>('POST', 'setup/settings/recalculate', { from }), { areas: ['setup'], done: (r) => `Working out ${count(r.count)} people. You can go on meanwhile.`, after: onClose })
  return (
    <Dialog
      open
      title="Work out attendance again?"
      onClose={onClose}
      onSubmit={() => from && go.mutate()}
      footer={
        <>
          <Button onClick={onClose}>Not now</Button>
          <Button kind="primary" submit disabled={!from} busy={go.isPending}>
            {from ? `From ${showDay(from, 'short')}` : 'Work out'}
          </Button>
        </>
      }
    >
      <div className="stack">
        <p className="muted">These rules count from now on. Days that are already worked out follow them only when you do this. Punches and corrections stay, and closed months do not change.</p>
        <DateField label="From" value={from} onChange={setFrom} max={today()} error={fieldError(go.error, 'from')} />
      </div>
    </Dialog>
  )
}

function Test({ unsaved, onClose }: { unsaved: boolean; onClose: () => void }) {
  const [to, setTo] = useState('')
  const send = useSend(() => call('POST', 'setup/settings/test-mail', { to }), { done: `Test sent to ${to}`, after: onClose })
  return (
    <Dialog
      open
      title="Send a test e-mail"
      onClose={onClose}
      onSubmit={() => send.mutate()}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button kind="primary" submit busy={send.isPending}>
            Send
          </Button>
        </>
      }
    >
      <div className="stack">
        {unsaved && <Note tone="late">Save your changes first. The test uses the stored settings.</Note>}
        <TextField label="To" value={to} onChange={setTo} autoFocus error={fieldError(send.error, 'to')} />
      </div>
    </Dialog>
  )
}
