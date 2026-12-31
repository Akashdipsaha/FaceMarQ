import { calm } from '@/lib/symbols'
import { type ReactNode, useCallback, useEffect, useMemo, useState } from 'react'
import { createPortal } from 'react-dom'
import { useNavigate } from 'react-router'
import type { MusterPage, MusterRow, MusterView } from '@/api/time'
import { call, url } from '@/app/api'
import { eachDay, firstOf, lastOf, monthOf, showDay, showMonth, today, weekday } from '@/lib/dates'
import { Button, Empty, MonthStepper, Note, Page, Segmented, count, toast } from '@/ui'
import { DayDrawer } from './DayDrawer.tsx'
import { Grid, type GridCell } from './Grid.tsx'
import { ClosedNote, FilterBar, SYMBOLS, symbolInfo, totalsOf, useAddress, usePages, usePeopleFilters } from './parts.tsx'

const VIEWS: { value: MusterView; label: string; width: number }[] = [
  { value: 'Symbol', label: 'Result', width: 38 },
  { value: 'Shift', label: 'Shift', width: 38 },
  { value: 'InOut', label: 'In and out', width: 56 },
  { value: 'Hours', label: 'Hours', width: 48 },
  { value: 'Overtime', label: 'Overtime', width: 48 },
  { value: 'LateEarly', label: 'Late and early', width: 48 },
]

export default function Muster() {
  const a = useAddress()
  const go = useNavigate()
  const filters = usePeopleFilters()
  const month = a.get('month') ?? monthOf(today())
  const view = VIEWS.find((v) => v.value === a.get('view')) ?? VIEWS[0]!
  const query = { month, view: view.value, ...filters }
  const list = usePages<MusterPage>('time/muster', query, 100)
  const rows = list.rows as MusterRow[] | undefined
  const days = useMemo(() => eachDay(firstOf(month), lastOf(month)), [month])
  const [open, setOpen] = useState<{ id: number; date: string } | null>(null)
  const [paper, setPaper] = useState<MusterRow[] | null>(null)
  const [printing, setPrinting] = useState(false)

  const names = useMemo(() => days.map((d) => showDay(d, 'full')), [days])
  const cell = useCallback(
    (row: MusterRow, c: number): GridCell | null => {
      const symbol = row.symbols[c]
      if (!symbol) return null
      const info = symbolInfo(symbol)
      const mark = row.corrected.includes(c)
      const value = row.values?.[c]
      return { text: view.value === 'Symbol' ? calm(symbol) : value ? <Value text={value} /> : null, tone: view.value === 'Symbol' ? info.tone : undefined, title: `${row.name}, ${names[c]}: ${info.name}${value ? `, ${value}` : ''}${mark ? ', corrected' : ''}`, mark }
    },
    [view.value, names],
  )
  const totals = useMemo(() => totalsOf({ worked: 0, single: 0, absent: 0, weeklyOff: 0, holiday: 0, leave: 0, duty: 0, late: 0, early: 0, workMinutes: 0, overtimeMinutes: 0, paid: 0 }).map((t) => ({ key: t.key, head: t.short, help: t.help, cell: (r: MusterRow) => sumsOf(r).get(t.key) })), [])
  const perDay = list.first?.days
  const foot = perDay && [
    { label: 'Present', cell: (c: number) => perDay[c]?.present || '' },
    // today is not over, so nobody counts as absent yet
    { label: 'Absent', cell: (c: number) => (days[c] === today() ? '' : perDay[c]?.absent || '') },
  ]

  const print = async () => {
    setPrinting(true)
    try {
      // paper needs everybody, not only the rows read so far
      const all: MusterRow[] = []
      for (;;) {
        const page = await call<MusterPage>('GET', url('time/muster', { ...query, skip: all.length, take: 200 }))
        all.push(...page.rows)
        if (!page.rows.length || all.length >= page.total) break
      }
      setPaper(all)
    } catch (e) {
      toast.error((e as Error).message)
    } finally {
      setPrinting(false)
    }
  }

  return (
    <Page
      wide
      title="Muster"
      lead="One line per person and one letter per day. Open a day to see why, or to correct it."
      actions={
        <>
          <MonthStepper value={month} onChange={(m) => a.set({ month: m === monthOf(today()) ? null : m })} />
          <Button icon="printer" busy={printing} onClick={() => void print()}>
            Print
          </Button>
          <Button icon="file-xls" href={url('time/muster/export', query)}>
            Excel
          </Button>
        </>
      }
    >
      <FilterBar />
      <div className="time-scroll-x no-print">
        <Segmented label="Show in each day" value={view.value} onChange={(v) => a.set({ view: v === 'Symbol' ? null : v })} options={VIEWS} />
      </div>
      <ClosedNote units={list.first?.closedFor ?? []} />
      {list.error && !rows ? (
        <Note tone="absent" action={<Button size="sm" onClick={list.again}>Try again</Button>}>
          {list.error.message}
        </Note>
      ) : (
        <Grid
          label={`Muster of ${showMonth(month)}`}
          rows={rows}
          days={days}
          width={view.width}
          cell={cell}
          onOpen={(r, c) => r.symbols[c] && setOpen({ id: r.employeeId, date: days[c]! })}
          onPerson={(r) => go(`/time/person/${r.employeeId}?month=${month}`)}
          totals={totals}
          foot={foot}
          onEnd={list.more}
          stale={list.stale}
          height="max(calc(100dvh - 350px), var(--time-list))"
          empty={
            <Empty icon="calendar-blank" title="Nobody to show">
              No person with these filters has a day in {showMonth(month)}.
            </Empty>
          }
        />
      )}
      <div className="row wrap between no-print">
        <SymbolLegend />
        {list.total != null && <span className="sm faint">{count(list.total)} people. A small corner marks a corrected day.</span>}
      </div>
      {open && <DayDrawer id={open.id} date={open.date} onDate={(d) => setOpen({ ...open, date: d })} onClose={() => setOpen(null)} />}
      {paper && (
        <Paper title={`Muster of ${showMonth(month)}`} onDone={() => setPaper(null)}>
          <table>
            <thead>
              <tr>
                <th>No.</th>
                <th>Name</th>
                {days.map((d) => (
                  <th key={d}>
                    {Number(d.slice(8))}
                    <br />
                    {'SMTWTFS'[weekday(d)]}
                  </th>
                ))}
                {totals.map((t) => (
                  <th key={t.key}>{t.head}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {paper.map((r) => (
                <tr key={r.employeeId}>
                  <td>{r.empNo}</td>
                  <td className="nowrap">{r.name}</td>
                  {days.map((d, c) => (
                    <td key={d}>{view.value === 'Symbol' ? calm(r.symbols[c] ?? '') : (r.values?.[c] ?? '')}</td>
                  ))}
                  {totals.map((t) => (
                    <td key={t.key}>{t.cell(r)}</td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
          <p>{SYMBOLS.map((s) => `${s.symbol} ${s.name.toLowerCase()}`).join(', ')}. Leave shows its own code.</p>
        </Paper>
      )}
    </Page>
  )
}

const sums = new WeakMap<MusterRow, Map<string, ReactNode>>()
function sumsOf(r: MusterRow) {
  let s = sums.get(r)
  if (!s) sums.set(r, (s = new Map(totalsOf(r.totals).map((t) => [t.key, t.value]))))
  return s
}

/** In and out stand below each other. */
const Value = ({ text }: { text: string }) => {
  const [a, b] = text.split(' ')
  return b ? (
    <span className="time-two">
      {a}
      <br />
      {b}
    </span>
  ) : (
    text
  )
}

export const SymbolLegend = () => (
  <ul className="time-symbols">
    {SYMBOLS.map((s) => (
      <li key={s.symbol}>
        <span className="time-tgrid-cell" data-tone={s.tone}>
          {s.symbol}
        </span>
        {s.name}
      </li>
    ))}
  </ul>
)

/** Puts a sheet beside the app and prints only that. */
export function Paper({ title, upright, children, onDone }: { title: string; /** For few columns, in larger letters. */ upright?: boolean; children: React.ReactNode; onDone: () => void }) {
  useEffect(() => {
    document.body.classList.add('time-printing')
    const t = setTimeout(() => {
      window.print()
      onDone()
    }, 50)
    return () => {
      clearTimeout(t)
      document.body.classList.remove('time-printing')
    }
  }, [])
  return createPortal(
    <div className="time-paper" data-upright={upright || undefined}>
      {upright && <style>{'@page { size: A4 portrait; margin: 12mm; }'}</style>}
      <h1>{title}</h1>
      {children}
    </div>,
    document.body,
  )
}
