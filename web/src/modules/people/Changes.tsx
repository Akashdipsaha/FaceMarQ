import { useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router'
import type { ChangeRow, ChangesSummary } from '@/api/people'
import { file, url, useApi } from '@/app/api'
import { useListChoices } from '@/app/focus'
import { addDays, addMonths, daysBetween, firstOf, lastOf, monthOf, showDay, showMonth, showRange, today } from '@/lib/dates'
import { Button, Columns, Combobox, DateField, Empty, type IconName, Note, NumberField, Page, Panel, Person, SelectField, Skeleton, Stat, Table, Tabs } from '@/ui'
import './people.css'
import { paneHeight, unitOptions } from './words'

type Kind = 'joined' | 'left' | 'moved' | 'birthdays' | 'anniversaries' | 'retiring'
const kinds: Record<Kind, { label: string; date: string; detail?: string; note?: boolean; icon: IconName; none: string; hint: string }> = {
  joined: { label: 'Joined', date: 'Joined', icon: 'user-plus', none: 'Nobody joined', hint: 'People appear here by their joining date.' },
  left: { label: 'Left', date: 'Last day', detail: 'Reason', note: true, icon: 'sign-out', none: 'Nobody left', hint: 'People appear here by their last day, also if they came back later.' },
  moved: { label: 'Transferred', date: 'Since', detail: 'Came from', note: true, icon: 'swap', none: 'Nobody was transferred', hint: 'Transfers between units, with planned ones.' },
  birthdays: { label: 'Birthdays', date: 'Birthday', detail: 'Turns', icon: 'confetti', none: 'No birthdays', hint: 'Only people whose birth date is entered can appear here.' },
  anniversaries: { label: 'Work anniversaries', date: 'Day', detail: 'Years completed', icon: 'medal', none: 'No anniversaries', hint: 'Counted from the joining date.' },
  retiring: { label: 'Retiring', date: 'Reaches the age on', detail: 'Age', icon: 'hourglass', none: 'Nobody reaches this age', hint: 'Only people whose birth date is entered can appear here.' },
}

const periods = () => {
  const t = today()
  const m = monthOf(t)
  const month = (n: number) => ({ from: firstOf(addMonths(m, n)), to: lastOf(addMonths(m, n)) })
  return [
    { value: 'this', label: 'This month', ...month(0) },
    { value: 'last', label: 'Last month', ...month(-1) },
    { value: 'next', label: 'Next month', ...month(1) },
    { value: 'next30', label: 'Next 30 days', from: t, to: addDays(t, 30) },
    { value: 'last90', label: 'Last 90 days', from: addDays(t, -89), to: t },
    { value: 'year', label: 'This year', from: `${t.slice(0, 4)}-01-01`, to: `${t.slice(0, 4)}-12-31` },
  ]
}

/** Who came, went and moved, and whose day is coming up. */
export default function Changes() {
  const go = useNavigate()
  const choices = useListChoices()
  const [params, setParams] = useSearchParams()
  const set = (patch: Record<string, string | number[] | null>) =>
    setParams(
      (before) => {
        const next = new URLSearchParams(before)
        for (const [k, v] of Object.entries(patch)) {
          next.delete(k)
          if (Array.isArray(v)) for (const x of v) next.append(k, String(x))
          else if (v) next.set(k, v)
        }
        return next
      },
      { replace: true },
    )
  const list = periods()
  const day = (k: string) => (/^\d{4}-\d\d-\d\d$/.test(params.get(k) ?? '') ? params.get(k) : null)
  const from = day('from') ?? list[0]!.from
  const to = day('to') ?? list[0]!.to
  const [own, setOwn] = useState(false)
  const preset = own ? 'own' : (list.find((p) => p.from === from && p.to === to)?.value ?? 'own')
  const wrong = to < from ? 'This is before the first day.' : daysBetween(from, to) > 366 ? 'Choose a period of up to one year.' : undefined
  const kind = (params.get('show') ?? 'joined') in kinds ? ((params.get('show') ?? 'joined') as Kind) : 'joined'
  const about = kinds[kind]
  const unit = params.getAll('unit').map(Number).filter(Boolean)
  const age = Math.min(80, Math.max(40, Number(params.get('age')) || 60))
  const filter = { from, to, unit, age }
  const { data: s, error: failed } = useApi<ChangesSummary>(wrong ? null : 'people/changes/summary', filter)
  const rows = useApi<ChangeRow[]>(wrong ? null : `people/changes/${kind}`, filter)
  const turnover = s && s.active + s.left > 0 ? Math.round((s.left / (s.active + s.left)) * 1000) / 10 : null

  return (
    <Page
      title="Joiners and leavers"
      actions={
        <Button icon="export" href={wrong ? undefined : url(`people/changes/${kind}/export`, filter)} disabled={!!wrong || !rows.data?.length}>
          Export
        </Button>
      }
    >
      <div className="filters" style={{ alignItems: 'flex-end' }}>
        <div style={{ width: 170 }}>
          <SelectField
            label="Period"
            value={preset}
            onChange={(v) => {
              const p = list.find((x) => x.value === v)
              setOwn(!p)
              if (p) set({ from: p.from, to: p.to })
            }}
            options={[...list.map(({ value, label }) => ({ value, label })), { value: 'own', label: 'Other days' }]}
          />
        </div>
        {preset === 'own' && (
          <>
            <div style={{ width: 170 }}>
              <DateField label="From" value={from} onChange={(d) => d && set({ from: d, to })} />
            </div>
            <div style={{ width: 170 }}>
              <DateField label="Until" value={to} onChange={(d) => d && set({ to: d, from })} error={wrong} />
            </div>
          </>
        )}
        {choices?.units.length !== 1 && (
          <div className="filter-wide">
            <Combobox multiple noun="units" label="Unit" icon="buildings" placeholder="All units" options={unitOptions(choices?.units)} value={unit} onChange={(u) => set({ unit: u })} />
          </div>
        )}
        {kind === 'retiring' && (
          <div style={{ width: 170 }}>
            <NumberField label="Retirement age" min={40} max={80} suffix="years" value={age} onChange={(a) => a != null && a >= 40 && a <= 80 && set({ age: a === 60 ? null : String(a) })} />
          </div>
        )}
        {preset !== 'own' && <span className="muted sm num changes-range">{showRange(from, to)}</span>}
      </div>

      {failed && <Note tone="absent">{failed.message}</Note>}
      <div className="profile-grid">
        <Panel title="Joined and left, last twelve months">
          {s ? (
            <Columns
              label="Joined and left by month"
              axis="Month"
              height={210}
              series={[
                { name: 'Joined', color: 'var(--series-1)' },
                { name: 'Left', color: 'var(--series-2)' },
              ]}
              data={s.months.map((m) => ({ label: showMonth(m.month.slice(0, 7)).slice(0, 3), full: showMonth(m.month.slice(0, 7)), values: [m.joined, m.left] }))}
            />
          ) : (
            <Skeleton h={210} />
          )}
        </Panel>
        <Panel title="In this period">
          <div className="stats">
            <Stat label="Joined" value={s?.joined} />
            <Stat label="Left" value={s?.left} />
            <Stat label="Difference" value={s ? `${s.joined > s.left ? '+' : ''}${s.joined - s.left}` : null} />
            <Stat label="Transferred" value={s?.moved} />
            <Stat label="Active today" value={s?.active} />
            <Stat label="Turnover" value={turnover == null ? null : `${turnover}%`} detail="Left, of all people" />
          </div>
        </Panel>
      </div>

      <Tabs label="Lists" value={kind} onChange={(k) => set({ show: k === 'joined' ? null : k })} tabs={(Object.keys(kinds) as Kind[]).map((k) => ({ value: k, label: kinds[k].label, count: s?.[k] }))} />
      <Panel flush>
        {rows.error ? (
          <Empty icon="warning-circle" title="The list could not be loaded" action={<Button onClick={() => void rows.refetch()}>Try again</Button>}>
            {rows.error.message}
          </Empty>
        ) : (
          <Table
            rows={rows.data}
            loading={rows.isLoading}
            stale={rows.isPlaceholderData}
            height={paneHeight('70vh')}
            rowKey={(r) => `${r.personId}-${r.date}`}
            onRow={(r) => void go(`/people/${r.personId}`)}
            empty={
              <Empty icon={about.icon} title={`${about.none} in this period`}>
                {about.hint}
              </Empty>
            }
            columns={[
              { key: 'name', head: 'Name', width: 250, phone: 'title', sortBy: (r) => r.name, cell: (r) => <Person name={r.name} sub={r.empNo} src={file(r.photoId)} /> },
              { key: 'date', head: about.date, width: 170, sortBy: (r) => r.date, phone: 'end', cell: (r) => <b className="num nowrap">{showDay(r.date, kind === 'birthdays' || kind === 'anniversaries' ? 'full' : 'normal')}</b> },
              !!about.detail && { key: 'detail', head: about.detail, width: 150, sortBy: (r) => (/^\d+$/.test(r.detail ?? '') ? Number(r.detail) : r.detail), cell: (r) => r.detail ?? '–' },
              { key: 'unit', head: 'Unit', width: 160, sortBy: (r) => r.unit, cell: (r) => r.unit },
              { key: 'department', head: 'Department', width: 170, sortBy: (r) => r.department, cell: (r) => r.department ?? <span className="faint">–</span> },
              { key: 'designation', head: 'Designation', sortBy: (r) => r.designation, cell: (r) => r.designation ?? <span className="faint">–</span> },
              about.note && { key: 'note', head: 'Note', cell: (r) => r.note ?? <span className="faint">–</span> },
            ]}
          />
        )}
      </Panel>
    </Page>
  )
}
