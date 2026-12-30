import { useEffect, useMemo, useState } from 'react'
import type { ImportCheck, ImportField, ImportOptions, ImportRow, TaskStarted } from '@/api/people'
import type { TaskInfo } from '@/api/platform'
import { call, refresh, useApi, useChoices, useSend } from '@/app/api'
import { useSession } from '@/app/session'
import { showDay } from '@/lib/dates'
import { Button, Checkbox, count, DefList, Empty, FileDrop, Icon, Meter, Note, Page, Panel, Pill, Segmented, SelectField, Skeleton, Stat, Steps, Switch, Table, type Tone } from '@/ui'
import './people.css'
import { paneHeight, people } from './words'

const start: ImportOptions = { mode: 'Both', columns: null, defaultRule: 'flexible', create: [], skipWrong: false, sendToTerminals: true }
type Mode = 'Both' | 'Add' | 'Update'
type Show = 'Wrong' | 'Add' | 'Update' | 'Same'
const actions: Record<string, [string, Tone | undefined]> = { Wrong: ['To correct', 'absent'], Add: ['New', 'ok'], Update: ['Changes', 'brand'], Same: ['No change', undefined] }

const pack = (file: File, options: ImportOptions) => {
  const form = new FormData()
  form.append('file', file, file.name)
  form.append('options', JSON.stringify(options))
  return form
}

/** Template, file, preview, import. The file stays in the browser and is sent again for each check. */
export default function Import() {
  const [file, setFile] = useState<File | null>(null)
  const [options, setOptions] = useState(start)
  const [task, setTask] = useState<number | null>(null)
  const check = useSend<{ file: File; options: ImportOptions }, ImportCheck>((x) => call('POST', 'people/import/check', pack(x.file, x.options)))
  const run = useSend<void, TaskStarted>(() => call('POST', 'people/import/run', pack(file!, options)), { areas: ['tasks'], after: (r) => setTask(r.taskId) })

  const look = (f: File, o: ImportOptions) => {
    setFile(f)
    setOptions(o)
    check.mutate({ file: f, options: o })
  }
  const restart = () => {
    setFile(null)
    setOptions(start)
    setTask(null)
    check.reset()
    run.reset()
  }
  const at = task != null ? 2 : file && check.data ? 1 : 0
  return (
    <Page title="Import from Excel" lead={at === 0 ? 'Add many people at once, or change what is known about people already here.' : undefined}>
      <Steps steps={['File', 'Check', 'Import']} at={at} />
      {task != null ? (
        <Running id={task} onAgain={restart} />
      ) : file && check.data ? (
        <Preview file={file} data={check.data} options={options} busy={check.isPending} starting={run.isPending} onChange={(o) => look(file, o)} onSet={setOptions} onRun={() => run.mutate()} onRestart={restart} />
      ) : (
        <Choose busy={check.isPending} error={check.error?.message} onFile={(f) => look(f, start)} />
      )}
    </Page>
  )
}

/* -------------------------------------------------------------------- file */

function Choose({ busy, error, onFile }: { busy: boolean; error?: string; onFile: (f: File) => void }) {
  const fields = useApi<ImportField[]>('people/import/fields')
  const groups = useMemo(() => [...new Set(fields.data?.map((f) => f.group))], [fields.data])
  return (
    <div className="profile-grid" data-even>
      <div className="stack">
        <Panel title="1. Fill in the file">
          <div className="next-steps" style={{ marginTop: 0 }}>
            <a href="/api/people/import/template">
              <Icon name="file-xls" size={24} />
              <span>
                <b>Empty template</b>
                <small>For new people, with lists to choose from and an explanation of each column</small>
              </span>
              <Icon name="download-simple" size={18} />
            </a>
            <a href="/api/people/import/template?filled=true">
              <Icon name="users-three" size={24} />
              <span>
                <b>File with everybody active</b>
                <small>Change what you need and send it back. Only the differences are saved</small>
              </span>
              <Icon name="download-simple" size={18} />
            </a>
          </div>
          <p className="muted sm" style={{ marginTop: 14 }}>
            For a part of the people, set filters in the directory and take the file from Export. Your own Excel file works too, as long as the headings are in the first row.
          </p>
        </Panel>
        <Panel title="2. Send it back">
          <div className="stack">
            <FileDrop accept=".xlsx" busy={busy} title={busy ? 'Reading the file' : 'Drop the Excel file here'} hint="An .xlsx file. Nothing is saved yet: you see first what would change." onFile={onFile} />
            {error && <Note tone="absent">{error}</Note>}
          </div>
        </Panel>
      </div>
      <Panel title="Columns" sub="Only the employee number is always needed. New people also need a name and a unit">
        {fields.error ? (
          <Empty icon="warning-circle" title="The columns could not be loaded" action={<Button onClick={() => void fields.refetch()}>Try again</Button>} />
        ) : !fields.data ? (
          <Skeleton h={320} />
        ) : (
          <div className="stack" style={{ gap: 6 }}>
            {groups.map((g, i) => (
              <details key={g} className="column-help" open={i === 0}>
                <summary>
                  {g} <span className="faint">{fields.data.filter((f) => f.group === g).length}</span>
                </summary>
                <DefList rows={fields.data.filter((f) => f.group === g).map((f) => [f.label, f.help])} />
              </details>
            ))}
          </div>
        )}
      </Panel>
    </div>
  )
}

/* ----------------------------------------------------------------- preview */

function Preview({ file, data: d, options, busy, starting, onChange, onSet, onRun, onRestart }: { file: File; data: ImportCheck; options: ImportOptions; busy: boolean; starting: boolean; onChange: (o: ImportOptions) => void; onSet: (o: ImportOptions) => void; onRun: () => void; onRestart: () => void }) {
  const { can } = useSession()
  const choices = useChoices()
  const fields = useApi<ImportField[]>('people/import/fields').data
  const label = (key: string) => fields?.find((f) => f.key === key)?.label ?? key
  const [show, setShow] = useState<Show | null>(null)
  const unmatched = d.columns.filter((c) => !c.field)
  const [matching, setMatching] = useState(false)
  const kinds = (['Wrong', 'Add', 'Update', 'Same'] as Show[]).map((k) => ({ k, n: { Wrong: d.wrong, Add: d.adds, Update: d.updates, Same: d.same }[k] })).filter((x) => x.n > 0)
  const now = kinds.find((x) => x.k === show)?.k ?? kinds[0]?.k ?? 'Same'
  const rows = d.preview.filter((r) => r.action === now)
  const all = kinds.find((x) => x.k === now)?.n ?? 0
  const todo = d.adds + d.updates
  const needsRule = d.adds > 0 && !d.columns.some((c) => c.field === 'shift' || c.field === 'mode' || c.field === 'autoGroup')
  const rules = [
    { value: 'flexible', label: 'Flexible hours, no shift' },
    ...(choices?.shifts ?? []).map((s) => ({ value: `s${s.id}`, label: `Fixed shift: ${s.name} (${s.code})` })),
    ...(choices?.autoGroups ?? []).map((g) => ({ value: `g${g.id}`, label: `Automatic shifts: ${g.name}` })),
  ]
  return (
    <>
      <Panel
        title={file.name}
        sub={`${count(d.rows)} rows. Nothing is saved yet`}
        actions={
          <Button kind="quiet" icon="arrow-counter-clockwise" onClick={onRestart}>
            Another file
          </Button>
        }
      >
        <div className="stack import-options" style={{ gap: 20, opacity: busy ? 0.6 : 1 }}>
          <div className="stats">
            <Stat label="New people" tone="ok" value={d.adds} />
            <Stat label="With changes" tone="brand" value={d.updates} />
            <Stat label="Without change" tone="away" value={d.same} />
            <Stat label="To correct" tone="absent" value={d.wrong} />
          </div>
          <Segmented<Mode> label="What the file may do" value={options.mode as Mode} onChange={(mode) => onChange({ ...options, mode })} options={[{ value: 'Both', label: 'Add and update' }, { value: 'Add', label: 'Only add' }, { value: 'Update', label: 'Only update' }]} />
          {(needsRule || d.adds > 0) && (
            <div className="fields">
              <SelectField label="Working rule of new people" hint="For rows that do not say it. Weekly off is Sunday unless the file says otherwise" value={options.defaultRule} onChange={(defaultRule) => onChange({ ...options, defaultRule })} options={rules} />
            </div>
          )}
          {d.adds > 0 && <Switch label="Send new people to the terminals of their unit" checked={options.sendToTerminals} onChange={(sendToTerminals) => onSet({ ...options, sendToTerminals })} />}
        </div>
      </Panel>

      {d.newValues.length > 0 && (
        <Panel title="Not in your lists yet" sub={can('setup.lists') ? 'Tick what should be added. For the others, correct the spelling in the file' : 'Correct the spelling in the file, or ask someone who may change the lists'}>
          <div className="row wrap" style={{ gap: '10px 26px' }}>
            {d.newValues.map((n) => {
              const key = `${n.field}|${n.name}`
              return (
                <Checkbox key={key} disabled={!n.allowed || busy} checked={options.create.includes(key)} onChange={(on) => onChange({ ...options, create: on ? [...options.create, key] : options.create.filter((k) => k !== key) })}>
                  <b>{n.name}</b>{' '}
                  <span className="muted">
                    {label(n.field).toLowerCase()}, {people(n.people)}
                  </span>
                </Checkbox>
              )
            })}
          </div>
          {d.newValues.some((n) => n.allowed && !options.create.includes(`${n.field}|${n.name}`)) && d.newValues.length > 1 && (
            <Button size="sm" kind="quiet" onClick={() => onChange({ ...options, create: d.newValues.filter((n) => n.allowed).map((n) => `${n.field}|${n.name}`) })}>
              Tick all
            </Button>
          )}
        </Panel>
      )}

      <Panel
        className={matching ? undefined : 'only-head'}
        title="Columns"
        sub={unmatched.length ? `${unmatched.length} of ${d.columns.length} are not used: ${unmatched.map((c) => c.heading).slice(0, 5).join(', ')}${unmatched.length > 5 ? ' and more' : ''}` : `All ${d.columns.length} were recognised`}
        actions={
          <Button size="sm" kind="quiet" iconEnd={matching ? 'caret-up' : 'caret-down'} onClick={() => setMatching(!matching)}>
            {matching ? 'Close' : 'Match by hand'}
          </Button>
        }
      >
        {matching ? (
          <div className="matching">
            {d.columns.map((c) => (
              <SelectField
                key={c.heading}
                label={c.heading}
                hint={c.sample ? `Such as ${c.sample}` : 'Empty in all rows'}
                value={c.field ?? ''}
                onChange={(to) => {
                  // every column is written down, so the server does not guess again
                  const columns = Object.fromEntries(d.columns.map((x) => [x.heading, x.heading === c.heading ? to || '' : x.field === to ? '' : (x.field ?? '')]))
                  onChange({ ...options, columns })
                }}
                options={[{ value: '', label: 'Do not use' }, ...(fields ?? []).map((f) => ({ value: f.key, label: f.label }))]}
              />
            ))}
          </div>
        ) : null}
      </Panel>

      <Panel flush className="import-table" title="Preview" actions={kinds.length > 1 && <Segmented<Show> label="Rows" value={now} onChange={setShow} options={kinds.map(({ k, n }) => ({ value: k, label: actions[k]![0], count: n }))} />} foot={rows.length < all && <span>The first {count(rows.length)} of {count(all)} are shown. All of them are checked.</span>}>
        <Table<ImportRow>
          rows={rows}
          rowKey={(r) => r.row}
          stale={busy}
          height={paneHeight('58vh')}
          empty={<Empty icon="table" title="Nothing to show" />}
          columns={[
            { key: 'row', head: 'Row', width: 70, cell: (r) => <span className="num faint">{r.row}</span> },
            {
              key: 'who',
              head: 'Person',
              width: 230,
              phone: 'title',
              cell: (r) => (
                <span className="two">
                  <b>{r.name ?? 'No name'}</b>
                  <small>{r.empNo ?? 'No number'}</small>
                </span>
              ),
            },
            {
              key: 'what',
              head: now === 'Wrong' ? 'What is wrong' : now === 'Update' ? 'Changes' : 'In the file',
              cell: (r) =>
                now === 'Wrong' ? (
                  <ul className="cell-errors">
                    {Object.entries(r.errors).map(([key, text]) => (
                      <li key={key}>
                        <b>{label(key)}</b>
                        <span>
                          {r.cells[key] && <span className="muted">“{r.cells[key]}” </span>}
                          {text}
                        </span>
                      </li>
                    ))}
                  </ul>
                ) : now === 'Update' ? (
                  r.changes.join(', ')
                ) : (
                  Object.entries(r.cells)
                    .filter(([k]) => k !== 'empNo' && k !== 'name')
                    .slice(0, 8)
                    .map(([k, v]) => `${label(k)}: ${/^\d{4}-\d\d-\d\d$/.test(v) ? showDay(v) : v}`)
                    .join(', ') || <span className="faint">–</span>
                ),
            },
            { key: 'action', head: 'Result', width: 130, phone: 'end', cell: (r) => <Pill tone={actions[r.action]?.[1]}>{actions[r.action]?.[0]}</Pill> },
          ]}
        />
      </Panel>

      <div className="import-foot">
        <div className="grow">
          {d.wrong > 0 && (
            <Checkbox checked={options.skipWrong} onChange={(skipWrong) => onSet({ ...options, skipWrong })}>
              Leave out the {d.wrong === 1 ? 'row' : `${count(d.wrong)} rows`} to correct
            </Checkbox>
          )}
          {!todo && !d.wrong && <span className="muted">The file changes nothing.</span>}
        </div>
        <Button kind="primary" size="lg" icon="check" busy={starting} disabled={busy || !todo || (d.wrong > 0 && !options.skipWrong)} onClick={onRun}>
          {todo ? `Import ${people(todo)}` : 'Import'}
        </Button>
      </div>
    </>
  )
}

/* ------------------------------------------------------------------ import */

function Running({ id, onAgain }: { id: number; onAgain: () => void }) {
  const [over, setOver] = useState(false)
  const t = useApi<TaskInfo[]>('tasks', {}, { every: over ? undefined : 1000 }).data?.find((x) => x.id === id)
  const ended = !!t && t.state !== 'Running' && t.state !== 'Waiting'
  useEffect(() => {
    if (!ended) return
    setOver(true)
    void refresh('people', 'choices')
  }, [ended])
  const failed = ended && t.state !== 'Done'
  return (
    <Panel title={ended ? (failed ? 'The import stopped' : 'Import finished') : 'Importing'}>
      <div className="stack">
        <Meter label="Progress" tone={failed ? 'absent' : ended ? 'ok' : undefined} value={ended && !failed ? 1 : (t?.done ?? 0)} max={ended && !failed ? 1 : Math.max(1, t?.total ?? 1)} />
        <p className={ended ? undefined : 'muted'}>{ended ? (t.message ?? (failed ? 'It stopped before the end. People who were already saved stay.' : 'Everything is saved.')) : 'You can leave this page. The bell tells you when it is done.'}</p>
        {ended && (
          <div className="row wrap">
            <Button kind="primary" to="/people">
              Open the directory
            </Button>
            <Button onClick={onAgain}>Import another file</Button>
          </div>
        )}
      </div>
    </Panel>
  )
}
