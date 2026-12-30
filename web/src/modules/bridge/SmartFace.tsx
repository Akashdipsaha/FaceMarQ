import { useEffect, useState } from 'react'
import type { SmartFaceChoices, SmartFaceConnect, SmartFaceFound, SmartFaceState } from '@/api/bridge'
import { call, fieldError, refresh, useApi, useSend } from '@/app/api'
import { addMonths, firstOf, lastOf, monthOf, showDay, showMonth } from '@/lib/dates'
import { Button, Checkbox, confirm, count, DateField, Empty, Field, Icon, type IconName, Meter, MonthStepper, Note, Page, Panel, Pill, SelectField, Skeleton, Spinner, Stat, Steps, Switch, TextField } from '@/ui'
import { Results } from './Results.tsx'
import { clockTime, moment } from './words.ts'
import './bridge.css'

const steps = ['Connect', 'Choose', 'Import', 'Follow until the switch-over']

export default function SmartFace() {
  const [busy, setBusy] = useState(false)
  const { data: s, isError, error, refetch } = useApi<SmartFaceState>('bridge/state', {}, { every: busy ? 1000 : 20_000 })
  const running = s?.run != null
  useEffect(() => {
    setBusy(running)
    // everything in the product may have changed
    if (busy && !running) void refresh()
  }, [running, busy])
  const [change, setChange] = useState(false)
  const at = !s?.login ? 0 : running ? 2 : s.result?.state === 'Done' ? 3 : 1

  return (
    <Page title="SmartFace import" lead="Copies units, people, terminals, punches and history from SmartFace. SmartFace is only read: nothing in it is changed.">
      {isError && !s ? (
        <Empty icon="warning-circle" title="This page cannot be loaded" action={<Button onClick={() => refetch()}>Try again</Button>}>
          {error.message}
        </Empty>
      ) : !s ? (
        <Panel>
          <div className="stack">
            <Skeleton w={260} h={22} />
            <Skeleton h={90} />
          </div>
        </Panel>
      ) : (
        <div className="stack" style={{ '--gap': 'var(--s-5)' } as React.CSSProperties}>
          <Steps steps={steps} at={at} />
          {s.login && !change ? <Connected s={s} onChange={() => setChange(true)} /> : <Connect s={s} onDone={() => setChange(false)} onCancel={s.login ? () => setChange(false) : undefined} />}
          {running && <Working s={s} />}
          {s.login && !running && s.result?.state === 'Done' && <Follow s={s} />}
          {s.result && !running && <Results result={s.result} />}
          {s.login && !running && !change && <Choose key={s.result?.startedAt ?? 'first'} s={s} />}
        </div>
      )}
    </Page>
  )
}

/* ---------------------------------------------------------------- connection */

function Connect({ s, onDone, onCancel }: { s: SmartFaceState; onDone: () => void; onCancel?: () => void }) {
  const [form, setForm] = useState<SmartFaceConnect>({ server: s.login?.server ?? '', database: s.login?.database ?? 'OLD_EMP', user: s.login?.user ?? '', password: '', checkCertificate: s.login?.checkCertificate ?? false })
  const set = (x: Partial<SmartFaceConnect>) => setForm((f) => ({ ...f, ...x }))
  const test = useSend(() => call<SmartFaceFound>('POST', 'bridge/connection', form), { areas: ['bridge'], done: (f) => `Connected: ${count(f.people)} people found`, after: onDone })
  const known = s.login && s.login.server === form.server?.trim() && s.login.user === form.user?.trim()
  return (
    <form
      onSubmit={(e) => {
        e.preventDefault()
        test.mutate()
      }}
    >
      <Panel
        title="Connect to SmartFace's database"
        sub="SmartFace keeps its data in Microsoft SQL Server. Ask whoever looks after that server for these details."
        foot={
          <div className="row end wrap grow">
            {onCancel && (
              <Button kind="quiet" onClick={onCancel}>
                Cancel
              </Button>
            )}
            <Button kind="primary" submit icon="plugs-connected" busy={test.isPending}>
              Test connection
            </Button>
          </div>
        }
      >
        <div className="stack">
          <div className="fields">
            <TextField label="Server" value={form.server ?? ''} onChange={(server) => set({ server })} placeholder="192.0.2.10,1433" hint="Address, then a comma and the port if it is not 1433." error={fieldError(test.error, 'server')} autoComplete="off" spellCheck={false} autoFocus={!s.login} />
            <TextField label="Database" value={form.database ?? ''} onChange={(database) => set({ database })} hint="Usually OLD_EMP." error={fieldError(test.error, 'database')} autoComplete="off" spellCheck={false} />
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

function Connected({ s, onChange }: { s: SmartFaceState; onChange: () => void }) {
  const { login, found } = s
  const again = useSend(() => call<SmartFaceFound>('POST', 'bridge/connection', { server: login?.server ?? null, database: login?.database ?? null, user: login?.user ?? null, password: '', checkCertificate: login?.checkCertificate ?? false } satisfies SmartFaceConnect), { areas: ['bridge'], done: 'SmartFace answers' })
  const forget = useSend(() => call('DELETE', 'bridge/connection'), { areas: ['bridge'], done: 'The login was deleted' })
  if (!login) return null
  return (
    <Panel
      title="Connected"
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
                if (await confirm({ title: 'Delete the login to SmartFace?', body: 'FaceMarq stops following SmartFace. Everything that was imported stays. You can connect again at any time.', action: 'Delete the login', danger: true })) forget.mutate()
              }}
            >
              Disconnect
            </Button>
          </>
        )
      }
    >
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

/* ------------------------------------------------------------------- choices */

type Flag = 'faces' | 'punches' | 'fixClock' | 'days' | 'users' | 'photos'

function Choose({ s }: { s: SmartFaceState }) {
  const [x, setX] = useState<SmartFaceChoices>(s.choices)
  const [all, setAll] = useState(s.choices.from == null)
  const set = (v: Partial<SmartFaceChoices>) => setX((o) => ({ ...o, ...v }))
  const start = useSend(() => call('POST', 'bridge/import', { ...x, from: all ? null : x.from }), { areas: ['bridge'] })
  const flag = (key: Flag, label: string, hint: string, disabled = false) => <Switch checked={x[key] && !disabled} disabled={disabled} onChange={(on) => set({ [key]: on })} label={label} hint={hint} />
  const again = s.result != null
  const month = monthOf(x.keepUntil)
  const plan: [IconName, string][] = [
    ['eye', 'SmartFace is only read, without locking anything, so people can go on working with it.'],
    ['users', `Units, lists, shifts, holidays, terminals and people are copied. ${again ? 'Records that are here already are only updated if they changed in SmartFace since the last import.' : 'Records with the same number or code that are here already are joined, not doubled.'}`],
    ...(x.punches ? ([['clock', `Punches ${all ? 'from the very first one' : `from ${showDay(x.from)}`} are copied.${x.fixClock ? ' Those from times when the server or a terminal had a wrong clock get their real time and a note.' : ''}`]] as [IconName, string][]) : []),
    ...(x.days ? ([['lock', `The days until ${showDay(lastOf(month))} are copied exactly as SmartFace worked them out, because wages were paid on them. These months are closed.`]] as [IconName, string][]) : []),
    ['arrows-clockwise', x.days ? `From ${showDay(firstOf(addMonths(month, 1)))} on, FaceMarq works the days out from the punches.` : 'FaceMarq works all days out from the punches, which can differ from what was paid.'],
    ...(x.users ? ([['lock-key', 'Accounts come without passwords and stay switched off until you set one.']] as [IconName, string][]) : []),
  ]
  return (
    <Panel
      title={again ? 'Import again' : 'What to bring'}
      sub={again ? 'Safe to repeat: nothing is there twice afterwards, and changes made in FaceMarq stay.' : 'Units, lists, shifts, holidays, terminals and people always come along, because everything else refers to them.'}
      foot={
        <div className="row between wrap grow">
          <span className="sm faint">{s.found && x.punches ? `About ${count(Math.max(2, Math.round(s.found.punches / 120_000)))} minutes for ${count(s.found.punches)} punches. You can leave this page.` : 'You can leave this page while it works.'}</span>
          <Button
            kind="primary"
            icon="download-simple"
            busy={start.isPending}
            onClick={async () => {
              if (s.before > 0 && !(await confirm({ title: `Import into a FaceMarq that has ${count(s.before)} people?`, body: 'People with the same employee number are joined with those from SmartFace, and SmartFace wins. It is best to start with an empty FaceMarq.', action: 'Import anyway' }))) return
              start.mutate()
            }}
          >
            {again ? 'Import again' : 'Start the import'}
          </Button>
        </div>
      }
    >
      <div className="stack" style={{ '--gap': 'var(--s-5)' } as React.CSSProperties}>
        <div className="bridge-options">
          {flag('faces', 'Faces', 'Only of people who still work here. New terminals then know them without a new photo.')}
          {flag('punches', 'Punches', 'With the corrections made in SmartFace and their reasons.')}
          {flag('fixClock', 'Correct wrong clocks', 'Finds periods that were stored hours too early after the server was moved.', !x.punches)}
          {flag('days', 'Days of closed months', 'Late, early, hours and overtime as they were paid.')}
          {flag('users', 'Accounts', 'Names and units, never passwords.')}
          {flag('photos', 'Punch photos', `Of the last 30 days. Slow, and they are deleted again soon.`, !x.punches)}
        </div>
        <div className="fields" style={{ maxWidth: 620 }}>
          <SelectField
            label="Punches and days"
            value={all ? 'all' : 'from'}
            onChange={(v) => {
              setAll(v === 'all')
              if (v === 'from' && !x.from) set({ from: s.found?.firstPunch?.slice(0, 10) ?? firstOf(month) })
            }}
            options={[
              { value: 'all', label: 'Everything' },
              { value: 'from', label: 'From a certain day' },
            ]}
          />
          {!all && <DateField label="From" value={x.from ?? null} onChange={(from) => set({ from })} error={fieldError(start.error, 'from') ?? (x.from ? null : 'Choose a day.')} />}
          {x.days && (
            <Field label="Last month to close" hint="Normally the last month that was paid." error={fieldError(start.error, 'keepUntil')}>
              {(a) => (
                <div {...a}>
                  <MonthStepper value={month} max={monthOf(s.lastClosedMonth)} onChange={(m) => set({ keepUntil: firstOf(m) })} />
                </div>
              )}
            </Field>
          )}
        </div>
        <div>
          <h3 style={{ marginBottom: 'var(--s-3)' }}>What will happen</h3>
          <ul className="bridge-plan">
            {plan.map(([icon, text]) => (
              <li key={text}>
                <Icon name={icon} size={18} />
                <span>{text}</span>
              </li>
            ))}
          </ul>
        </div>
      </div>
    </Panel>
  )
}

/* ------------------------------------------------------------------ progress */

function Working({ s }: { s: SmartFaceState }) {
  const stop = useSend(() => call('POST', 'bridge/import/stop'), { areas: ['bridge'] })
  const run = s.run
  if (!run) return null
  const done = run.stages.filter((x) => x.state === 'Done').length
  return (
    <Panel
      title="Importing"
      sub={run.stopping ? 'Stopping after the current step.' : `Step ${Math.min(done + 1, run.stages.length)} of ${run.stages.length}, started ${moment(run.startedAt)}. You can leave this page; it goes on.`}
      actions={
        <Button
          size="sm"
          icon="stop"
          disabled={run.stopping}
          busy={stop.isPending}
          onClick={async () => {
            if (await confirm({ title: 'Stop the import?', body: 'What was copied so far stays. You can start again later; nothing will be there twice.', action: 'Stop the import' })) stop.mutate()
          }}
        >
          Stop
        </Button>
      }
    >
      <ol className="bridge-stages" aria-live="polite">
        {run.stages.map((x) => (
          <li key={x.title} data-state={x.state}>
            {x.state === 'Running' ? <Spinner size={18} /> : <Icon name={x.state === 'Done' ? 'check-circle' : 'circle'} size={20} fill={x.state === 'Done'} style={x.state === 'Done' ? { color: 'var(--ok)' } : undefined} />}
            {x.state === 'Running' ? <b>{x.title}</b> : <span>{x.title}</span>}
            <span className="sm faint num">{x.done > 0 ? (x.total > x.done ? `${count(x.done)} of ${count(x.total)}` : count(x.done)) : x.state === 'Done' ? 'Done' : ''}</span>
            {x.state === 'Running' && x.total > 0 && <Meter value={x.done} max={x.total} label={x.title} />}
          </li>
        ))}
      </ol>
    </Panel>
  )
}

/* ----------------------------------------------------------------- following */

const every = [2, 5, 10, 15, 30, 60].map((n) => ({ value: n, label: `Every ${n} minutes` }))

function Follow({ s }: { s: SmartFaceState }) {
  const f = s.follow
  const save = useSend((x: { on: boolean; minutes: number }) => call('PUT', 'bridge/follow', x), { areas: ['bridge'], done: (_, x) => (x.on ? 'FaceMarq follows SmartFace' : 'FaceMarq no longer follows SmartFace') })
  const now = useSend(() => call<SmartFaceState['follow']>('POST', 'bridge/follow/now'), { areas: ['bridge', 'time', 'today', 'people'], done: (r) => (r.problem ? 'SmartFace did not answer' : 'Up to date with SmartFace') })
  return (
    <Panel
      title="Follow SmartFace"
      sub="Until the switch-over, terminals keep talking to SmartFace. FaceMarq fetches new punches, people and changes every few minutes, so both show the same."
      actions={f.on && <Pill tone={f.problem ? 'late' : 'ok'} live={!f.problem} icon="warning">{f.problem ? 'SmartFace is away' : 'Following'}</Pill>}
    >
      <div className="stack">
        <div className="row between wrap top">
          <Switch
            checked={f.on}
            disabled={save.isPending}
            onChange={async (on) => {
              if (!on && !(await confirm({ title: 'Stop following SmartFace?', body: 'Do this on the day of the switch-over, when the terminals talk to FaceMarq. Everything fetched so far stays.', action: 'Stop following' }))) return
              save.mutate({ on, minutes: f.minutes })
            }}
            label="Follow SmartFace"
            hint={f.on ? 'Switch this off when the terminals talk to FaceMarq.' : 'Nothing new arrives from SmartFace while this is off.'}
          />
          <div className="row wrap">
            <SelectField size="sm" aria-label="How often" value={f.minutes} options={every} onChange={(minutes) => save.mutate({ on: f.on, minutes })} />
            <Button size="sm" icon="arrows-clockwise" disabled={!f.on} busy={now.isPending} onClick={() => now.mutate()}>
              Fetch now
            </Button>
          </div>
        </div>
        {f.on && f.problem && (
          <Note tone="late">
            {f.problem} FaceMarq keeps trying and then fetches what is missing. {f.lastGood ? `Last contact ${moment(f.lastGood)}.` : ''}
          </Note>
        )}
        {(f.on || f.lastGood) && (
          <div className="bridge-stats">
            <Stat label="Last fetched" value={f.lastGood ? moment(f.lastGood) : 'Not yet'} />
            <Stat label="New punches" value={f.newPunches} detail="since it was switched on" />
            <Stat label="Changed records" value={f.changedRecords} detail="people, units, terminals and so on" />
          </div>
        )}
      </div>
    </Panel>
  )
}
