import { useState } from 'react'
import type { SystemState, SystemTask } from '@/api/setup'
import { refresh, useApi } from '@/app/api'
import { useLive } from '@/app/live'
import { Failed, GoBack, UpdateDialog, useLook, useUpdate } from '@/app/Updater'
import { daysBetween, showDay } from '@/lib/dates'
import { Button, DefList, Empty, IconButton, Meter, Note, Page, Panel, Pill, Skeleton, Stat, Table, type Tone, count, toast } from '@/ui'
import { moment, usePages } from './parts.tsx'

const size = (b: number) => {
  const units = ['B', 'KB', 'MB', 'GB', 'TB']
  let i = 0
  let n = b
  while (n >= 1000 && i < units.length - 1) (n /= 1024), i++
  return `${n.toLocaleString('en-IN', { maximumFractionDigits: n < 10 && i > 1 ? 1 : 0 })} ${units[i]}`
}
const TABLES: Record<string, string> = { punches: 'Punches', days: 'Worked-out days', audit_entries: 'Audit trail', employees: 'People', faces: 'Faces', stored_files: 'List of files', terminal_jobs: 'Transfers to devices', terminal_people: 'People on devices', device_templates: 'Templates of devices', work_rules: 'Working rules', roster_days: 'Roster', sign_ins: 'Sign-ins', units: 'Units', punch_issues: 'Unclear punches', employee_units: 'Units of people', old_links: 'Links to imported data' }
const STATES: Record<string, { label: string; tone?: Tone }> = { Running: { label: 'Running', tone: 'holiday' }, Done: { label: 'Done', tone: 'ok' }, Failed: { label: 'Failed', tone: 'absent' } }

export default function System() {
  const { data: s, error } = useApi<SystemState>('setup/system', {}, { every: 60_000 })
  const list = usePages<{ rows: SystemTask[]; total: number }>('setup/system/tasks', {}, 20)
  useLive('task', () => void refresh('setup'))
  const late = s ? (s.daysUntil ? daysBetween(s.daysUntil, s.today) : null) : 0
  const tight = s && s.diskFree < Math.max(5 * 2 ** 30, s.diskTotal * 0.05)
  if (error && !s)
    return (
      <Page title="System">
        <Note tone="absent">{error.message}</Note>
      </Page>
    )
  return (
    <Page title="System" lead="How the server is doing. Send this page along when you ask for help.">
      <div className="st-figures">
        <div className="panel">
          <Stat label="Version" icon="seal-check" tone="ok" value={s?.version} detail={s ? `Running since ${moment(s.startedAt)}` : ' '} />
        </div>
        <div className="panel">
          <Stat label="Database" icon="database" tone="holiday" value={s ? size(s.databaseBytes) : null} detail={s ? `Pictures and files: ${size(s.filesBytes)}` : ' '} />
        </div>
        <div className="panel">
          <Stat label="Free disk space" icon="hard-drives" tone={tight ? 'absent' : 'ok'} value={s ? size(s.diskFree) : null} detail={s ? `of ${size(s.diskTotal)}` : ' '} />
          <Meter label="Used disk space" value={s ? s.diskTotal - s.diskFree : 0} max={s?.diskTotal ?? 1} tone={tight ? 'absent' : 'holiday'} />
        </div>
        <div className="panel">
          <Stat label="Last nightly run" icon="moon-stars" tone={late === 0 ? 'ok' : 'late'} value={s ? (late === 0 ? 'Today' : s.daysUntil ? showDay(s.daysUntil, 'short') : 'Not yet') : null} detail={s ? (late === 0 ? 'Today is prepared for everybody' : 'It prepares each new day shortly after midnight') : ' '} />
        </div>
      </div>
      {tight && <Note tone="absent">The disk is almost full. Free some space soon, or no more punches can be stored.</Note>}
      {s && late != null && late > 0 && <Note tone="late">The last days were not prepared. Restart the server; it makes up for them by itself.</Note>}
      <div className="split">
        <Panel flush title="Tasks" sub="Work that runs in the background">
          <Table
            rows={list.rows as SystemTask[] | undefined}
            loading={list.loading}
            rowKey={(t) => t.id}
            onEnd={list.more}
            height={420}
            caption="Tasks"
            columns={[
              {
                key: 'title',
                head: 'Task',
                phone: 'title',
                cell: (t) => (
                  <span className="st-two">
                    <b>{t.title}</b>
                    <span>{t.state === 'Running' && t.total ? `${count(t.done)} of ${count(t.total)}` : t.message}</span>
                  </span>
                ),
              },
              { key: 'by', head: 'Started by', width: 140, phone: 'hide', cell: (t) => t.startedBy ?? 'FaceMarQ' },
              { key: 'at', head: 'Started', width: 150, cell: (t) => <span className="nowrap">{moment(t.startedAt)}</span> },
              { key: 'state', head: 'State', width: 110, phone: 'end', cell: (t) => <Pill tone={STATES[t.state]?.tone} live={t.state === 'Running'}>{STATES[t.state]?.label ?? t.state}</Pill> },
            ]}
            empty={<Empty icon="list-checks" title="No tasks yet">Imports and long calculations appear here.</Empty>}
          />
        </Panel>
        <div className="stack" style={{ gap: 20 }}>
          <Update />
          <Panel title="Backup" sub="FaceMarQ cannot check your backups, so please look after them">
            <div className="stack">
              <p className="muted">On Windows, run this once in an administrator window, with the letter of another disk. Windows then makes a copy every night:</p>
              <Copyable text="powershell -ExecutionPolicy Bypass -File C:\FaceMarQ\facemarq.ps1 backup -To E:\Backups -Daily" />
              <p className="muted">With Docker a copy is written to the folder backups every day. Copy it to another machine.</p>
              <Note tone="late">
                Keep the file <b>facemarq.key</b> as well, apart from the backups. Without it faces, photos and identity numbers cannot be read any more.
              </Note>
            </div>
          </Panel>
          <Panel title="Details">
            {s ? (
              <DefList
                rows={[
                  ['Signed in now', count(s.usersOnline)],
                  ['Open alerts', count(s.openAlerts)],
                  ['E-mail', s.mailReady ? 'Set up' : 'Not set up'],
                  ['Files', `${count(s.files)} in ${s.dataFolder}`],
                  ['Database', `PostgreSQL ${s.databaseVersion}`],
                  ...s.tables.map((t): [string, string] => [TABLES[t.name] ?? t.name.replaceAll('_', ' '), `${size(t.bytes)}, about ${count(t.rows)} lines`]),
                  ['Runs on', `${s.runtime}, ${s.machine}`],
                ]}
              />
            ) : (
              <Skeleton h={320} r={10} />
            )}
          </Panel>
        </div>
      </div>
    </Page>
  )
}

/** Only where this installation can update itself, and only for administrators. */
function Update() {
  const u = useUpdate()
  const look = useLook()
  const [open, setOpen] = useState(false)
  if (!u) return null
  const runs = u.step !== 'None'
  return (
    <Panel
      title="Update"
      sub={u.latest ? `Version ${u.latest} is ready` : u.checkedAt ? `Newest version, looked up ${moment(u.checkedAt)}` : 'Not looked up yet'}
      actions={
        u.latest || runs ? (
          <Button kind="primary" size="sm" icon="download-simple" busy={runs} onClick={() => setOpen(true)}>
            {u.step === 'GoBack' ? 'Going back' : runs ? 'Updating' : 'Update'}
          </Button>
        ) : (
          <Button size="sm" icon="arrow-clockwise" busy={look.isPending} onClick={() => look.mutate()}>
            Look now
          </Button>
        )
      }
    >
      <div className="stack">
        {u.failed && <Failed version={u.failed} />}
        {u.error && <Note tone="absent">{u.error}</Note>}
        {u.checkError && <Note tone="late">{u.checkError}</Note>}
        <p className="muted">FaceMarQ looks for new versions every few hours. An administrator installs them with one click, here or at the top of the page.</p>
        {u.back && (
          <div className="row between wrap">
            <span className="muted">Something wrong since the last update? Go back to the version before. All data stays.</span>
            <GoBack s={u} onGoing={() => setOpen(true)} />
          </div>
        )}
      </div>
      {open && <UpdateDialog s={u} onClose={() => setOpen(false)} />}
    </Panel>
  )
}

function Copyable({ text }: { text: string }) {
  return (
    <div className="st-code">
      <code>{text}</code>
      <IconButton
        icon="copy"
        size="sm"
        label="Copy"
        onClick={() =>
          (navigator.clipboard ? navigator.clipboard.writeText(text) : Promise.reject()).then(
            () => toast.ok('Copied'),
            () => toast.error('The browser does not allow copying. Select the text instead.'),
          )
        }
      />
    </div>
  )
}
