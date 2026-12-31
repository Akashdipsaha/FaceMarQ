import { useEffect, useState } from 'react'
import type { CopyChoices, CopyConnect, CopyFound, CopyState } from '@/api/bridge'
import { call, fieldError, refresh, useApi, useSend } from '@/app/api'
import { useSession } from '@/app/session'
import { addMonths, firstOf, lastOf, monthOf, showDay, showMonth } from '@/lib/dates'
import { Button, Checkbox, confirm, count, DateField, Empty, Field, Icon, type IconName, Meter, MonthStepper, Note, Page, Panel, Pill, SelectField, Skeleton, Spinner, Stat, Steps, Switch, TextField } from '@/ui'
import { Connection } from './Connection.tsx'
import { Results } from './Results.tsx'
import { clockTime, moment } from './words.ts'
import './bridge.css'

const steps = ['Connect', 'Choose', 'Import', 'Follow until the switch-over']

export default function ImportPage() {
  const [busy, setBusy] = useState(false)
  const { data: s, isError, error, refetch } = useApi<CopyState>('bridge/state', {}, { every: busy ? 1000 : 20_000 })
  const running = s?.run != null
  useEffect(() => {
    setBusy(running)
    // everything in the product may have changed
    if (busy && !running) void refresh()
  }, [running, busy])
  const [change, setChange] = useState(false)
  const at = !s?.login ? 0 : running ? 2 : s.result?.state === 'Done' ? 3 : 1

  return (
    <Page title="Import old records" lead="Copies units, people, terminals, punches and history from the old system. The old system is only read: nothing in it is changed.">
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
          <Connection s={s} change={change} setChange={setChange} />
          {running && <Working s={s} />}
          {s.login && !running && s.result?.state === 'Done' && <Follow s={s} />}
          {s.result && !running && <Results result={s.result} />}
          {s.login && !running && !change && <Choose key={s.result?.startedAt ?? 'first'} s={s} />}
        </div>
      )}
    </Page>
  )
}

/* ------------------------------------------------------------------- choices */

type Flag = 'faces' | 'punches' | 'fixClock' | 'days' | 'users' | 'photos'

function Choose({ s }: { s: CopyState }) {
  // the old accounts bring administrators with them, and only administrators make those
  const { isAdmin } = useSession()
  const [x, setX] = useState<CopyChoices>({ ...s.choices, users: s.choices.users && isAdmin })
  const [all, setAll] = useState(s.choices.from == null)
  const set = (v: Partial<CopyChoices>) => setX((o) => ({ ...o, ...v }))
  const start = useSend(() => call('POST', 'bridge/import', { ...x, from: all ? null : x.from }), { areas: ['bridge'] })
  const flag = (key: Flag, label: string, hint: string, disabled = false) => <Switch checked={x[key] && !disabled} disabled={disabled} onChange={(on) => set({ [key]: on })} label={label} hint={hint} />
  const again = s.result != null
  const month = monthOf(x.keepUntil)
  const plan: [IconName, string][] = [
    ['eye', 'The old system is only read, without locking anything, so people can go on working with it.'],
    ['users', `Units, lists, shifts, holidays, terminals and people are copied. ${again ? 'Records that are here already are only updated if they changed in the old system since the last import.' : 'Records with the same number or code that are here already are joined, not doubled.'}`],
    ...(x.punches ? ([['clock', `Punches ${all ? 'from the very first one' : `from ${showDay(x.from)}`} are copied.${x.fixClock ? ' Those from times when the server or a terminal had a wrong clock get their real time and a note.' : ''}`]] as [IconName, string][]) : []),
    ...(x.days ? ([['lock', `The days until ${showDay(lastOf(month))} are copied exactly as the old system worked them out, because wages were paid on them. These months are closed.`]] as [IconName, string][]) : []),
    ['arrows-clockwise', x.days ? `From ${showDay(firstOf(addMonths(month, 1)))} on, FaceMarQ works the days out from the punches.` : 'FaceMarQ works all days out from the punches, which can differ from what was paid.'],
    ...(x.users ? ([['lock-key', 'Accounts come without passwords and stay switched off until you set one.']] as [IconName, string][]) : []),
  ]
  return (
    <Panel
      title={again ? 'Import again' : 'What to bring'}
      sub={again ? 'Safe to repeat: nothing is there twice afterwards, and changes made in FaceMarQ stay.' : 'Units, lists, shifts, holidays, terminals and people always come along, because everything else refers to them.'}
      foot={
        <div className="row between wrap grow">
          <span className="sm faint">{s.found && x.punches ? `About ${count(Math.max(2, Math.round(s.found.punches / 120_000)))} minutes for ${count(s.found.punches)} punches. You can leave this page.` : 'You can leave this page while it works.'}</span>
          <Button
            kind="primary"
            icon="download-simple"
            busy={start.isPending}
            onClick={async () => {
              if (s.before > 0 && !(await confirm({ title: `Import into a FaceMarQ that has ${count(s.before)} people?`, body: 'People with the same employee number are joined with those from the old system, and the old system wins. It is best to start with an empty FaceMarQ.', action: 'Import anyway' }))) return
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
          {flag('punches', 'Punches', 'With the corrections made in the old system and their reasons.')}
          {flag('fixClock', 'Correct wrong clocks', 'Finds periods that were stored hours too early after the server was moved.', !x.punches)}
          {flag('days', 'Days of closed months', 'Late, early, hours and overtime as they were paid.')}
          {isAdmin && flag('users', 'Accounts', 'Names and units, never passwords.')}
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

function Working({ s }: { s: CopyState }) {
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

function Follow({ s }: { s: CopyState }) {
  const f = s.follow
  const save = useSend((x: { on: boolean; minutes: number }) => call('PUT', 'bridge/follow', x), { areas: ['bridge'], done: (_, x) => (x.on ? 'FaceMarQ follows the old system' : 'FaceMarQ no longer follows the old system') })
  const now = useSend(() => call<CopyState['follow']>('POST', 'bridge/follow/now'), { areas: ['bridge', 'time', 'today', 'people'], done: (r) => (r.problem ? 'The old system did not answer' : 'Up to date with the old system') })
  return (
    <Panel
      title="Follow the old system"
      sub="Until the switch-over, terminals keep talking to the old system. FaceMarQ fetches new punches, people and changes every few minutes, so both show the same."
      actions={f.on && <Pill tone={f.problem ? 'late' : 'ok'} live={!f.problem} icon="warning">{f.problem ? 'The old system is away' : 'Following'}</Pill>}
    >
      <div className="stack">
        <div className="row between wrap top">
          <Switch
            checked={f.on}
            disabled={save.isPending}
            onChange={async (on) => {
              if (!on && !(await confirm({ title: 'Stop following the old system?', body: 'Do this on the day of the switch-over, when the terminals talk to FaceMarQ. Everything fetched so far stays.', action: 'Stop following' }))) return
              save.mutate({ on, minutes: f.minutes })
            }}
            label="Follow the old system"
            hint={f.on ? 'Switch this off when the terminals talk to FaceMarQ.' : 'Nothing new arrives from the old system while this is off.'}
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
            {f.problem} FaceMarQ keeps trying and then fetches what is missing. {f.lastGood ? `Last contact ${moment(f.lastGood)}.` : ''}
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
