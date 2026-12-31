import { useState } from 'react'
import { Link } from 'react-router'
import type { Agreement, ImportNote, MonthCheck, MonthSums, CopyResult } from '@/api/bridge'
import { monthOf, showDay, showMonth } from '@/lib/dates'
import { count, Empty, Icon, Note, Panel, Pill, Stat, Table, Tabs } from '@/ui'
import { hours, moment } from './words.ts'

type View = 'notes' | 'counts' | 'months' | 'agreement'

/** What the last import did, what differs, and what somebody should look at. */
export function Results({ result: r }: { result: CopyResult }) {
  const [view, setView] = useState<View>('notes')
  const good = r.state === 'Done'
  const sum = (k: 'added' | 'changed' | 'left') => r.counts.reduce((n, c) => n + c[k], 0)
  const decide = r.notes.filter((n) => n.decide)
  return (
    <Panel flush title="Last import" sub={r.finishedAt ? `${good ? 'Finished' : 'Ended'} ${moment(r.finishedAt)}` : `Started ${moment(r.startedAt)}`} actions={<Pill tone={good ? 'ok' : r.state === 'Stopped' ? 'late' : 'absent'} icon={good ? 'check-circle' : 'warning'}>{good ? 'Complete' : r.state === 'Stopped' ? 'Stopped' : 'Failed'}</Pill>}>
      {r.message && (
        <div style={{ padding: 'var(--s-4) 18px 0' }}>
          <Note tone={r.state === 'Stopped' ? 'late' : 'absent'}>{r.message}</Note>
        </div>
      )}
      {r.counts.length > 0 && (
        <>
          <div className="bridge-stats" style={{ padding: 'var(--s-4) 18px' }}>
            <Stat label="New records" value={sum('added')} />
            <Stat label="Updated" value={sum('changed')} />
            <Stat label="Left out" value={sum('left')} detail="explained below" />
            <Stat label="To decide" value={decide.length} detail={decide.length ? 'look at these first' : 'nothing to do'} tone={decide.length ? 'late' : 'ok'} />
            {r.agreement && <Stat label="Same result" value={percent(r.agreement)} detail="FaceMarq compared with the old system" />}
          </div>
          <div style={{ paddingInline: 'var(--s-3)' }}>
            <Tabs<View>
              label="Result"
              value={view}
              onChange={setView}
              tabs={[
                { value: 'notes', label: 'To look at', count: r.notes.length },
                { value: 'counts', label: 'Counts' },
                { value: 'months', label: 'Closed months', hidden: r.months.length === 0 },
                { value: 'agreement', label: 'Comparison', hidden: !r.agreement },
              ]}
            />
          </div>
          {view === 'notes' && <Notes notes={r.notes} />}
          {view === 'counts' && (
            <Table
              rows={r.counts}
              rowKey={(c) => c.name}
              keepOnPhone
              columns={[
                { key: 'name', head: 'What', cell: (c) => <b>{c.name}</b>, pin: true },
                { key: 'read', head: 'In the old system', cell: (c) => count(c.read), align: 'right' },
                { key: 'added', head: 'New', cell: (c) => count(c.added), align: 'right' },
                { key: 'changed', head: 'Updated', cell: (c) => count(c.changed), align: 'right' },
                { key: 'same', head: 'Unchanged', cell: (c) => count(c.same), align: 'right' },
                { key: 'left', head: 'Left out', cell: (c) => count(c.left), align: 'right' },
              ]}
            />
          )}
          {view === 'months' && <Months months={r.months} />}
          {view === 'agreement' && r.agreement && <Compared a={r.agreement} />}
        </>
      )}
    </Panel>
  )
}

const percent = (a: Agreement) => (a.days === 0 ? '–' : `${(Math.floor((a.same / a.days) * 1000) / 10).toFixed(1)}%`)

function Notes({ notes }: { notes: ImportNote[] }) {
  if (notes.length === 0) return <Empty icon="check-circle" title="Nothing to look at">Everything in the old system fitted into FaceMarq.</Empty>
  return (
    <div>
      {notes.map((n) => (
        <details key={n.key} className="bridge-note">
          <summary>
            <Icon name={n.decide ? 'warning' : 'info'} size={20} fill style={{ color: n.decide ? 'var(--late)' : 'var(--ink-3)' }} />
            <span>
              <b>{n.title}</b>
            </span>
            <span className="tag num">{count(n.total)}</span>
            <Icon name="caret-down" size={14} />
          </summary>
          <div className="inside">
            <p>{n.meaning}</p>
            <ul tabIndex={0} aria-label={n.title}>
              {n.lines.map((l, i) => (
                <li key={i}>
                  {l.link ? (
                    <Link className="link" to={l.link}>
                      {l.text}
                    </Link>
                  ) : (
                    <b>{l.text}</b>
                  )}
                  {l.detail && <span>{l.detail}</span>}
                </li>
              ))}
              {n.total > n.lines.length && (
                <li>
                  <span>And {count(n.total - n.lines.length)} more</span>
                </li>
              )}
            </ul>
          </div>
        </details>
      ))}
    </div>
  )
}

function Months({ months }: { months: MonthCheck[] }) {
  const rows = [...months].reverse()
  const pair = (pick: (s: MonthSums) => number, show: (n: number) => string = count) => (m: MonthCheck) => {
    const [a, b] = [pick(m.old), pick(m.here)]
    return (
      <span title={a === b ? undefined : `The old system ${show(a)}, FaceMarq ${show(b)}`}>
        {show(b)}
        {a !== b && <span className="faint"> ({b > a ? '+' : '−'}{show(Math.abs(b - a))})</span>}
      </span>
    )
  }
  const differ = rows.filter((m) => JSON.stringify(m.old) !== JSON.stringify(m.here)).length
  return (
    <>
      <p className="sm" style={{ padding: 'var(--s-3) 18px', margin: 0, color: 'var(--ink-2)' }}>
        {differ === 0 ? `All ${count(rows.length)} months have the same sums here as in the old system.` : `${count(differ)} of ${count(rows.length)} months differ. The difference is shown in brackets.`} One punch counts as present; days off are not absences.
      </p>
      <Table
        rows={rows}
        rowKey={(m) => m.month}
        keepOnPhone
        height={420}
        columns={[
          { key: 'month', head: 'Month', cell: (m) => <b>{showMonth(monthOf(m.month))}</b>, pin: true, width: 150 },
          { key: 'days', head: 'Days', cell: pair((s) => s.days), align: 'right' },
          { key: 'present', head: 'Present', cell: pair((s) => s.present), align: 'right' },
          { key: 'absent', head: 'Absent', cell: pair((s) => s.absent), align: 'right' },
          { key: 'late', head: 'Late', cell: pair((s) => s.late), align: 'right' },
          { key: 'early', head: 'Early', cell: pair((s) => s.early), align: 'right' },
          { key: 'work', head: 'Hours worked', cell: pair((s) => s.workMinutes, hours), align: 'right' },
          { key: 'overtime', head: 'Overtime hours', cell: pair((s) => s.overtimeMinutes, hours), align: 'right' },
        ]}
      />
    </>
  )
}

function Compared({ a }: { a: Agreement }) {
  return (
    <>
      <p className="sm" style={{ padding: 'var(--s-3) 18px', margin: 0, color: 'var(--ink-2)', maxWidth: '90ch' }}>
        FaceMarq worked out {count(a.days)} days of {count(a.people)} people from {showDay(a.from)} to {showDay(a.to)} again from their punches. {count(a.same)} came out exactly as in the old system, to the minute. This was only a check: the closed days stay as the old system had them.
      </p>
      <Table
        rows={a.differences}
        rowKey={(d) => d.what}
        columns={[
          { key: 'what', head: 'What differs first', cell: (d) => <b>{d.what}</b>, phone: 'title' },
          { key: 'days', head: 'Days', cell: (d) => count(d.days), align: 'right', width: 90 },
          { key: 'example', head: 'Example', cell: (d) => <span className="sm">{d.example}</span> },
        ]}
        empty={<Empty icon="check-circle" title="Every day came out the same" />}
      />
    </>
  )
}
