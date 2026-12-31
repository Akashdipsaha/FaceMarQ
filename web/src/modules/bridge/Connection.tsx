import { useEffect, useState } from 'react'
import type { CopyConnect, CopyFound, CopyState } from '@/api/bridge'
import { call, fieldError, useApi, useSend } from '@/app/api'
import { showDay } from '@/lib/dates'
import { Button, Checkbox, confirm, count, Note, Panel, Skeleton, Stat, TextField } from '@/ui'
import { clockTime, moment } from './words.ts'
import './bridge.css'

/** The same connection under Setup, Settings, where somebody looks for it first. */
/** @param onTyped Tells the page around it whether something is typed that is not saved. */
export function SqlServer({ onTyped }: { onTyped: (typed: boolean) => void }) {
  const { data: s, error } = useApi<CopyState>('bridge/state', {}, { every: 15_000 })
  const [change, setChange] = useState(false)
  if (!s) return error ? <Note tone="absent">{error.message}</Note> : <Skeleton h={220} r={16} />
  return s.run ? <Note>Records are being imported at this moment. The connection can be changed when that has finished.</Note> : <Connection s={s} change={change} setChange={setChange} onTyped={onTyped} />
}

export function Connection({ s, change, setChange, onTyped }: { s: CopyState; change: boolean; setChange: (on: boolean) => void; onTyped?: (typed: boolean) => void }) {
  return s.login && !change ? <Connected s={s} onChange={() => setChange(true)} /> : <Connect s={s} onDone={() => setChange(false)} onCancel={s.login ? () => setChange(false) : undefined} onTyped={onTyped} />
}

function Connect({ s, onDone, onCancel, onTyped }: { s: CopyState; onDone: () => void; onCancel?: () => void; onTyped?: (typed: boolean) => void }) {
  const [start] = useState<CopyConnect>({ server: s.login?.server ?? '', database: s.login?.database ?? '', user: s.login?.user ?? '', password: '', checkCertificate: s.login?.checkCertificate ?? false })
  const [form, setForm] = useState(start)
  const typed = JSON.stringify(form) !== JSON.stringify(start)
  useEffect(() => {
    onTyped?.(typed)
    return () => onTyped?.(false)
  }, [typed, onTyped])
  const set = (x: Partial<CopyConnect>) => setForm((f) => ({ ...f, ...x }))
  const test = useSend(() => call<CopyFound>('POST', 'bridge/connection', form), { areas: ['bridge'], done: (f) => `Connected: ${count(f.people)} people found`, after: onDone })
  const known = s.login && s.login.server === form.server?.trim() && s.login.user === form.user?.trim()
  return (
    <form
      onSubmit={(e) => {
        e.preventDefault()
        test.mutate()
      }}
    >
      <Panel
        title="Connect to the old system's database"
        sub="The old system keeps its data in Microsoft SQL Server. FaceMarQ only reads there. Ask whoever looks after that server for these details."
        foot={
          <div className="row end wrap grow">
            {onCancel && (
              <Button kind="quiet" onClick={onCancel}>
                Cancel
              </Button>
            )}
            <Button kind="primary" submit icon="plugs-connected" busy={test.isPending}>
              {s.login ? 'Test and save' : 'Test connection'}
            </Button>
          </div>
        }
      >
        <div className="stack">
          {s.result && s.login && <Note>For a new address, login or password of the same old system. The records here are matched with that system, so a database with other people does not belong here.</Note>}
          <div className="fields">
            <TextField label="Server" value={form.server ?? ''} onChange={(server) => set({ server })} placeholder="192.0.2.10,1433" hint="Address, then a comma and the port if it is not 1433." error={fieldError(test.error, 'server')} autoComplete="off" spellCheck={false} autoFocus={!s.login} />
            <TextField label="Database" value={form.database ?? ''} onChange={(database) => set({ database })} hint="Ask for its name together with the login." error={fieldError(test.error, 'database')} autoComplete="off" spellCheck={false} />
            <TextField label="User" value={form.user ?? ''} onChange={(user) => set({ user })} hint="A login that may only read is best." error={fieldError(test.error, 'user')} autoComplete="off" spellCheck={false} />
            <TextField type="password" label="Password" value={form.password ?? ''} onChange={(password) => set({ password })} hint={known ? 'Leave empty to keep the stored one.' : 'Stored encrypted and never shown again.'} error={fieldError(test.error, 'password')} autoComplete="new-password" />
          </div>
          <div>
            <Checkbox checked={form.checkCertificate} onChange={(checkCertificate) => set({ checkCertificate })}>
              Check the certificate of the server
            </Checkbox>
            <p className="sm faint" style={{ margin: '4px 0 0 27px' }}>
              {fieldError(test.error, 'checkCertificate') ?? 'The connection is always encrypted. Tick this only if the server has a certificate this computer trusts.'}
            </p>
          </div>
        </div>
      </Panel>
    </form>
  )
}

function Connected({ s, onChange }: { s: CopyState; onChange: () => void }) {
  const { login, found } = s
  const problem = s.follow.on ? s.follow.problem : null
  const again = useSend(() => call<CopyFound>('POST', 'bridge/connection', { server: login?.server ?? null, database: login?.database ?? null, user: login?.user ?? null, password: '', checkCertificate: login?.checkCertificate ?? false } satisfies CopyConnect), { areas: ['bridge'], done: 'The old system answers' })
  const forget = useSend(() => call('DELETE', 'bridge/connection'), { areas: ['bridge'], done: 'The login was deleted' })
  if (!login) return null
  return (
    <Panel
      title={problem ? 'The old system does not answer' : 'Connected'}
      sub={`${login.database} on ${login.server}, as ${login.user}${found ? `. Checked ${moment(found.at)}.` : ''}`}
      actions={
        s.run == null && (
          <>
            <Button size="sm" icon="arrows-clockwise" busy={again.isPending} onClick={() => again.mutate()}>
              Check again
            </Button>
            <Button size="sm" icon="pencil-simple" onClick={onChange}>
              Change
            </Button>
            <Button
              size="sm"
              kind="quiet"
              icon="link-break"
              busy={forget.isPending}
              onClick={async () => {
                if (await confirm({ title: 'Delete the login to the old system?', body: 'FaceMarQ stops following the old system. Everything that was imported stays. You can connect again at any time.', action: 'Delete the login', danger: true })) forget.mutate()
              }}
            >
              Disconnect
            </Button>
          </>
        )
      }
    >
      {problem && !again.error && (
        <Note tone="absent">
          {problem} {s.follow.lastGood ? `Last contact ${moment(s.follow.lastGood)}. ` : ''}If the address, login or password changed, click Change.
        </Note>
      )}
      {again.error && <Note tone="absent">{again.error.message}</Note>}
      {found && !again.error && (
        <div className="bridge-stats">
          <Stat label="Units" value={found.units} />
          <Stat label="People" value={found.people} detail={`${count(found.active)} work there now`} />
          <Stat label="Terminals" value={found.terminals} />
          <Stat label="Punches" value={found.punches} />
          <Stat label="First punch" value={showDay(found.firstPunch)} />
          <Stat label="Last punch" value={showDay(found.lastPunch)} detail={found.lastPunch ? `at ${clockTime(found.lastPunch)}` : undefined} />
        </div>
      )}
    </Panel>
  )
}
