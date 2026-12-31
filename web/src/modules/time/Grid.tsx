import { useVirtualizer } from '@tanstack/react-virtual'
import { type CSSProperties, type ReactNode, memo, useEffect, useId, useLayoutEffect, useMemo, useRef, useState } from 'react'
import { file } from '@/app/api'
import { type Day, weekday } from '@/lib/dates'
import { Avatar, Skeleton, type Tone } from '@/ui'
import { today } from './parts.tsx'

export type GridPerson = { employeeId: number; name: string; empNo: string; photoId: string | null; department: string | null; unit: string }
export type GridCell = { text: ReactNode; tone?: Tone; title: string; /** quiet = taken from the rule, not set by hand */ quiet?: boolean; mark?: boolean; locked?: boolean }
export type Block = { r0: number; c0: number; r1: number; c1: number }
export const blockOf = (b: Block) => ({ top: Math.min(b.r0, b.r1), bottom: Math.max(b.r0, b.r1), left: Math.min(b.c0, b.c1), right: Math.max(b.c0, b.c1) })

type Props<T extends GridPerson> = {
  label: string
  rows: T[] | undefined
  days: Day[]
  width: number
  cell: (row: T, day: number) => GridCell | null
  /** Pressed or clicked. Leave out when `block` is used to select. */
  onOpen?: (row: T, day: number) => void
  onPerson?: (row: T) => void
  totals?: { key: string; head: string; help: string; cell: (row: T) => ReactNode }[]
  foot?: { label: string; cell: (day: number) => ReactNode }[]
  /** Selecting cells by dragging, with shift, by a name or by a day. */
  block?: Block | null
  onBlock?: (b: Block | null) => void
  onKey?: (e: React.KeyboardEvent) => void
  onEnd?: () => void
  stale?: boolean
  empty: ReactNode
  height: string
}

const ROW = 40
const WEEKDAYS = ['Su', 'Mo', 'Tu', 'We', 'Th', 'Fr', 'Sa']

/** People down, days across. Names and days stay in view, and only the rows on screen exist. */
export function Grid<T extends GridPerson>(p: Props<T>) {
  const { rows, days, width, totals = [], foot = [], block, onBlock } = p
  const id = useId()
  const scroller = useRef<HTMLDivElement>(null)
  const [at, setAt] = useState({ r: 0, c: 0 })
  const dragging = useRef(false)
  const v = useVirtualizer({ count: rows?.length ?? 0, getScrollElement: () => scroller.current, estimateSize: () => ROW, overscan: 10 })
  const items = v.getVirtualItems()
  const lastSeen = items.at(-1)?.index ?? 0
  useEffect(() => {
    if (rows && lastSeen >= rows.length - 10) p.onEnd?.()
  }, [lastSeen, rows?.length])
  useEffect(() => {
    const stop = () => (dragging.current = false)
    window.addEventListener('pointerup', stop)
    return () => window.removeEventListener('pointerup', stop)
  }, [])

  // The cells are only drawn again when what they show changes, so they ask here for what a press means now.
  const act = useRef<Act>(null!)
  act.current = {
    down: (r, c, e) => {
      setAt({ r, c })
      if (!onBlock) return
      if (e.shiftKey && block) onBlock({ ...block, r1: r, c1: c })
      else {
        dragging.current = e.pointerType === 'mouse'
        onBlock({ r0: r, c0: c, r1: r, c1: c })
      }
    },
    over: (r, c) => dragging.current && block && onBlock?.({ ...block, r1: r, c1: c }),
    open: (r, c) => rows?.[r] && p.onOpen?.(rows[r], c),
  }

  const columns = { '--cols': `var(--names) repeat(${days.length}, minmax(${width}px, 1fr))${totals.length ? ` repeat(${totals.length}, 54px)` : ''}` } as CSSProperties
  const sel = block ? blockOf(block) : null

  // A month that includes today opens at today, not at its first days. Done before anything is painted, so nothing is seen to move.
  const now = today()
  const todayAt = days.indexOf(now)
  useLayoutEffect(() => {
    const box = scroller.current
    if (!box || !rows || todayAt < 0) return
    const names = parseFloat(getComputedStyle(box).getPropertyValue('--names'))
    const w = Math.max(width, (box.scrollWidth - names - totals.length * 54) / days.length)
    const end = names + (todayAt + 1) * w
    if (end > box.clientWidth) box.scrollLeft = end - box.clientWidth + 8
  }, [!rows, days, width])

  // rows that stay in view while scrolling are handed back as they were, so React skips them
  const drawn = useMemo(() => new Map<number, ReactNode>(), [p, at])

  const go = (r: number, c: number, extend: boolean) => {
    const next = { r: Math.max(0, Math.min((rows?.length ?? 1) - 1, r)), c: Math.max(0, Math.min(days.length - 1, c)) }
    setAt(next)
    v.scrollToIndex(next.r)
    const box = scroller.current
    if (box) {
      // keep the day clear of the names
      const names = parseFloat(getComputedStyle(box).getPropertyValue('--names'))
      const w = Math.max(width, (box.scrollWidth - names - totals.length * 54) / days.length)
      const x = next.c * w
      if (x < box.scrollLeft) box.scrollLeft = x
      else if (x + w > box.scrollLeft + box.clientWidth - names) box.scrollLeft = x + w - box.clientWidth + names
    }
    onBlock?.(extend && block ? { ...block, r1: next.r, c1: next.c } : { r0: next.r, c0: next.c, r1: next.r, c1: next.c })
  }
  const key = (e: React.KeyboardEvent) => {
    const step = { ArrowUp: [-1, 0], ArrowDown: [1, 0], ArrowLeft: [0, -1], ArrowRight: [0, 1], PageUp: [-10, 0], PageDown: [10, 0], Home: [0, -99], End: [0, 99] }[e.key]
    if (step) {
      e.preventDefault()
      go(at.r + step[0]!, at.c + step[1]!, e.shiftKey)
    } else if (e.key === 'Enter' && rows?.[at.r] && p.onOpen) {
      e.preventDefault()
      p.onOpen(rows[at.r]!, at.c)
    } else if (e.key === 'Escape' && block) onBlock?.(null)
    else p.onKey?.(e)
  }

  if (rows && !rows.length) return <>{p.empty}</>
  return (
    <div
      ref={scroller}
      className="time-tgrid"
      role="grid"
      aria-label={p.label}
      aria-rowcount={(rows?.length ?? 0) + 1}
      aria-colcount={days.length + totals.length + 1}
      aria-multiselectable={onBlock ? true : undefined}
      aria-activedescendant={rows?.length ? `${id}-${at.r}-${at.c}` : undefined}
      tabIndex={0}
      data-stale={p.stale || undefined}
      data-picks={!!onBlock || undefined}
      style={{ ...columns, maxHeight: p.height }}
      onKeyDown={key}
    >
      <div className="time-tgrid-row time-tgrid-head" role="row">
        <div className="time-tgrid-name" role="columnheader">
          Person
        </div>
        {days.map((d, c) => {
          const head = (
            <>
              <span>{WEEKDAYS[weekday(d)]}</span>
              <b className="num">{Number(d.slice(8))}</b>
            </>
          )
          return onBlock ? (
            <button key={d} type="button" role="columnheader" tabIndex={-1} className="time-tgrid-day" data-sunday={weekday(d) === 0 || undefined} data-today={d === now || undefined} title="Select this day for everybody" onClick={() => rows && onBlock({ r0: 0, c0: c, r1: rows.length - 1, c1: c })}>
              {head}
            </button>
          ) : (
            <div key={d} role="columnheader" className="time-tgrid-day" data-sunday={weekday(d) === 0 || undefined} data-today={d === now || undefined}>
              {head}
            </div>
          )
        })}
        {totals.map((t) => (
          <div key={t.key} role="columnheader" className="time-tgrid-sum" title={t.help}>
            {t.head}
          </div>
        ))}
      </div>
      {!rows ? (
        <div className="stack" style={{ padding: 16 }}>
          {Array.from({ length: 8 }, (_, i) => (
            <Skeleton key={i} h={24} />
          ))}
        </div>
      ) : (
        <div role="rowgroup" style={{ height: v.getTotalSize(), position: 'relative' }}>
          {items.map((i) => {
            const known = drawn.get(i.index)
            if (known) return known
            const row = rows[i.index]!
            const inside = sel && i.index >= sel.top && i.index <= sel.bottom ? sel : null
            const made = (
              <div key={row.employeeId} role="row" aria-rowindex={i.index + 2} className="time-tgrid-row" style={{ transform: `translateY(${i.start}px)` }}>
                <button
                  type="button"
                  role="rowheader"
                  tabIndex={-1}
                  className="time-tgrid-name"
                  title={onBlock ? 'Select all days of this person' : `${row.name}, ${row.empNo}`}
                  onClick={(e) => (onBlock ? onBlock({ r0: e.shiftKey && block ? block.r0 : i.index, c0: 0, r1: i.index, c1: days.length - 1 }) : p.onPerson?.(row))}
                >
                  <Avatar name={row.name} src={file(row.photoId)} size={26} />
                  <span>
                    <b>{row.name}</b>
                    <small>{row.empNo}</small>
                  </span>
                </button>
                {days.map((d, c) => (
                  <Cell
                    key={d}
                    id={`${id}-${i.index}-${c}`}
                    data={p.cell(row, c)}
                    picked={!!inside && c >= inside.left && c <= inside.right}
                    active={at.r === i.index && at.c === c}
                    sunday={weekday(d) === 0}
                    r={i.index}
                    c={c}
                    act={act}
                  />
                ))}
                {totals.map((t) => (
                  <div key={t.key} role="gridcell" className="time-tgrid-sum num">
                    {t.cell(row)}
                  </div>
                ))}
              </div>
            )
            drawn.set(i.index, made)
            return made
          })}
        </div>
      )}
      {!!rows && !!foot.length && (
        <div className="time-tgrid-foot" role="rowgroup">
          {foot.map((f) => (
            <div key={f.label} className="time-tgrid-row" role="row">
              <div className="time-tgrid-name" role="rowheader">
                {f.label}
              </div>
              {days.map((d, c) => (
                <div key={d} role="gridcell" className="time-tgrid-count num">
                  {f.cell(c)}
                </div>
              ))}
              {totals.map((t) => (
                <div key={t.key} className="time-tgrid-sum" />
              ))}
            </div>
          ))}
        </div>
      )}
    </div>
  )
}

type Act = { down: (r: number, c: number, e: React.PointerEvent) => void; over: (r: number, c: number) => void; open: (r: number, c: number) => void }
type CellProps = { id: string; data: GridCell | null; picked: boolean; active: boolean; sunday: boolean; r: number; c: number; act: React.RefObject<Act> }
const Cell = memo(
  function Cell({ id, data, picked, active, sunday, r, c, act }: CellProps) {
    return (
      <div id={id} role="gridcell" aria-selected={picked} aria-label={data?.title} title={data?.title} className="time-tgrid-cell num" data-tone={data?.tone} data-quiet={data?.quiet || undefined} data-mark={data?.mark || undefined} data-locked={data?.locked || undefined} data-picked={picked || undefined} data-active={active || undefined} data-sunday={sunday || undefined} onPointerDown={(e) => act.current.down(r, c, e)} onPointerEnter={() => act.current.over(r, c)} onClick={() => act.current.open(r, c)}>
        {data?.text}
      </div>
    )
  },
  (a, b) => a.id === b.id && a.picked === b.picked && a.active === b.active && a.data?.text === b.data?.text && a.data?.tone === b.data?.tone && a.data?.title === b.data?.title && a.data?.quiet === b.data?.quiet && a.data?.mark === b.data?.mark && a.data?.locked === b.data?.locked,
)
