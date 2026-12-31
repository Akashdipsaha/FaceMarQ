import { useVirtualizer } from '@tanstack/react-virtual'
import { type CSSProperties, type ReactNode, useMemo, useRef, useState } from 'react'
import { AnimatePresence, motion } from 'motion/react'
import { Button } from './Button.tsx'
import { Checkbox } from './fields.tsx'
import { Icon } from './Icon.tsx'
import { Skeleton, count } from './marks.tsx'

export type Column<T> = {
  key: string
  head: ReactNode
  cell: (row: T, index: number) => ReactNode
  align?: 'right' | 'center'
  width?: number | string
  /** Makes the heading a sort button. With server sorting return anything; only its presence matters. */
  sortBy?: (row: T) => string | number | null | undefined
  /** Stays in view while the table scrolls sideways. */
  pin?: boolean
  /** Plain-text heading for phones, when `head` is not text. */
  label?: string
  /** On phones each row becomes a card: `title` is its first line, `hide` leaves the column out. */
  phone?: 'title' | 'hide' | 'end'
  total?: ReactNode
}
export type Sort = { key: string; desc: boolean }

type Props<T> = {
  rows: readonly T[] | undefined
  columns: readonly (Column<T> | false | null | undefined)[]
  rowKey: (row: T) => string | number
  onRow?: (row: T) => void
  /** Pass both to sort on the server. Leave out to sort the rows given. */
  sort?: Sort | null
  onSort?: (s: Sort) => void
  selected?: ReadonlySet<string | number>
  onSelect?: (keys: Set<string | number>) => void
  /** Shown while the first rows load. */
  loading?: boolean
  /** Dims the rows while newer ones are fetched. */
  stale?: boolean
  empty?: ReactNode
  dense?: boolean
  /** Scrolls inside this height. Needed for very long lists, which are then drawn a screenful at a time. */
  height?: number | string
  /** Keep the table layout on phones, for grids where columns are compared. */
  keepOnPhone?: boolean
  rowProps?: (row: T) => { 'data-tone'?: string; style?: CSSProperties; className?: string }
  caption?: string
  /** Called when the end of the list comes into view. */
  onEnd?: () => void
}

const cmp = (a: string | number | null | undefined, b: string | number | null | undefined) => {
  if (a == null || a === '') return b == null || b === '' ? 0 : 1
  if (b == null || b === '') return -1
  return typeof a === 'number' && typeof b === 'number' ? a - b : String(a).localeCompare(String(b), 'en-IN', { numeric: true, sensitivity: 'base' })
}

export function Table<T>(p: Props<T>) {
  const { rows, rowKey, onRow, selected, onSelect, loading, stale, empty, dense, height, keepOnPhone, rowProps, caption, onEnd } = p
  const columns = useMemo(() => p.columns.filter((c): c is Column<T> => !!c), [p.columns])
  const [own, setOwn] = useState<Sort | null>(null)
  const sort = p.onSort ? (p.sort ?? null) : own
  const scroller = useRef<HTMLDivElement>(null)

  const sorted = useMemo(() => {
    if (!rows || p.onSort || !own) return rows
    const by = columns.find((c) => c.key === own.key)?.sortBy
    if (!by) return rows
    // empty values stay last in both directions
    return [...rows].sort((a, b) => {
      const [x, y] = [by(a), by(b)]
      const blank = (v: unknown) => v == null || v === ''
      return blank(x) || blank(y) ? cmp(x, y) : own.desc ? cmp(y, x) : cmp(x, y)
    })
  }, [rows, own, columns, p.onSort])

  const list = sorted ?? []
  const virtual = height != null && list.length > 60
  const rowH = dense ? 37 : 49
  const v = useVirtualizer({ count: virtual ? list.length : 0, getScrollElement: () => scroller.current, estimateSize: () => rowH, overscan: 12, getItemKey: (i) => rowKey(list[i]!) })
  // Only the rows on screen exist, so columns that fit themselves to their content would twitch while somebody scrolls. With a
  // width for all but one column the table keeps still.
  const sized = columns.filter((c) => typeof c.width === 'number')
  const fixed = height != null && sized.length >= columns.length - 1 ? sized.reduce((n, c) => n + (c.width as number), onSelect ? 52 : 0) + (sized.length < columns.length ? 176 : 0) : 0
  const items = virtual ? v.getVirtualItems() : null
  const padTop = items?.[0]?.start ?? 0
  const padEnd = items?.length ? v.getTotalSize() - items[items.length - 1]!.end : 0

  const last = useRef<number | null>(null)
  const shift = useRef(false)
  const toggle = (row: T, index: number) => {
    if (!onSelect) return
    const next = new Set(selected)
    const on = !next.has(rowKey(row))
    const [from, to] = shift.current && last.current != null ? [Math.min(last.current, index), Math.max(last.current, index)] : [index, index]
    for (let i = from; i <= to; i++) {
      const k = rowKey(list[i]!)
      if (on) next.add(k)
      else next.delete(k)
    }
    last.current = index
    onSelect(next)
  }
  const onThisList = selected ? list.filter((r) => selected.has(rowKey(r))).length : 0
  const span = columns.length + (onSelect ? 1 : 0)

  // While somebody scrolls, only this table draws itself again, with the same props. Rows that stay in view are handed back
  // as they were, so React has nothing to do for them.
  const drawn = useMemo(() => new Map<string | number, ReactNode>(), [p, sorted])
  const line = (row: T, index: number) => {
    const key = rowKey(row)
    const known = drawn.get(key)
    if (known) return known
    const extra = rowProps?.(row)
    const made = (
      <tr
        key={key}
        data-index={index}
        // cards on phones and rows with two lines are taller than the estimate
        ref={virtual ? v.measureElement : undefined}
        data-selected={selected?.has(key) || undefined}
        tabIndex={onRow ? 0 : undefined}
        onClick={(e) => {
          if (!onRow || (e.target as HTMLElement).closest('button, a, input, label, [data-stop]') || window.getSelection()?.toString()) return
          onRow(row)
        }}
        onKeyDown={(e) => {
          if (onRow && e.key === 'Enter' && e.target === e.currentTarget) onRow(row)
        }}
        {...extra}
      >
        {onSelect && (
          // The checkbox keeps its click to itself and reports a change. A click beside it selects as well, so nobody has to aim.
          <td className="tick" onMouseDown={(e) => e.shiftKey && e.preventDefault()} onClickCapture={(e) => (shift.current = e.shiftKey)} onClick={(e) => (e.stopPropagation(), toggle(row, index))}>
            <Checkbox checked={!!selected?.has(key)} onChange={() => toggle(row, index)} aria-label="Select this row" />
          </td>
        )}
        {columns.map((c) => (
          <td key={c.key} data-align={c.align} data-phone={c.phone} data-label={c.label ?? (typeof c.head === 'string' ? c.head : undefined)} className={c.pin ? 'pin' : undefined}>
            {c.cell(row, index)}
          </td>
        ))}
      </tr>
    )
    drawn.set(key, made)
    return made
  }

  if (!loading && rows && !rows.length && empty) return <>{empty}</>
  return (
    <div
      ref={scroller}
      className="table-wrap"
      style={{ '--table-max': height == null ? undefined : typeof height === 'number' ? `${height}px` : height } as CSSProperties}
      onScroll={
        onEnd &&
        ((e) => {
          const el = e.currentTarget
          if (el.scrollHeight - el.scrollTop - el.clientHeight < 600) onEnd()
        })
      }
    >
      <table className={`table${stale ? ' stale' : ''}`} data-clickable={!!onRow || undefined} data-dense={dense || undefined} data-cards={!keepOnPhone || undefined} data-fixed={!!fixed || undefined} style={{ '--table-min': `${fixed}px` } as CSSProperties} aria-busy={loading || stale || undefined}>
        {caption && <caption className="sr">{caption}</caption>}
        <colgroup>
          {onSelect && <col style={{ width: 52 }} />}
          {columns.map((c) => (
            <col key={c.key} style={{ width: c.width }} />
          ))}
        </colgroup>
        <thead>
          <tr>
            {onSelect && (
              <th className="tick">
                <Checkbox
                  aria-label="Select all rows shown"
                  checked={!!list.length && onThisList === list.length}
                  indeterminate={onThisList > 0}
                  onChange={(on) => {
                    const next = new Set(selected)
                    for (const r of list) on ? next.add(rowKey(r)) : next.delete(rowKey(r))
                    onSelect(next)
                  }}
                />
              </th>
            )}
            {columns.map((c) => {
              const active = sort?.key === c.key
              return (
                <th key={c.key} data-align={c.align} className={c.pin ? 'pin' : undefined} aria-sort={active ? (sort!.desc ? 'descending' : 'ascending') : undefined}>
                  {c.sortBy ? (
                    <button type="button" onClick={() => (p.onSort ?? setOwn)({ key: c.key, desc: active ? !sort!.desc : c.align === 'right' })}>
                      {c.head}
                      <Icon name={active ? (sort!.desc ? 'caret-down' : 'caret-up') : 'caret-up-down'} size={13} style={{ opacity: active ? 1 : 0.45 }} />
                    </button>
                  ) : (
                    c.head
                  )}
                </th>
              )
            })}
          </tr>
        </thead>
        <tbody>
          {loading && !rows
            ? Array.from({ length: 8 }, (_, i) => (
                <tr key={`wait-${i}`} aria-hidden>
                  {onSelect && <td />}
                  {columns.map((c, n) => (
                    <td key={c.key} data-align={c.align} data-phone={c.phone}>
                      <Skeleton w={`${n ? 40 + ((i * 17 + n * 29) % 45) : 72}%`} h={14} />
                    </td>
                  ))}
                </tr>
              ))
            : items
              ? [
                  padTop > 0 && (
                    <tr key="top" aria-hidden className="gap" style={{ height: padTop }}>
                      <td colSpan={span} style={{ padding: 0, border: 0 }} />
                    </tr>
                  ),
                  ...items.map((it) => line(list[it.index]!, it.index)),
                  padEnd > 0 && (
                    <tr key="end" aria-hidden className="gap" style={{ height: padEnd }}>
                      <td colSpan={span} style={{ padding: 0, border: 0 }} />
                    </tr>
                  ),
                ]
              : list.map(line)}
        </tbody>
        {columns.some((c) => c.total != null) && !!list.length && (
          <tfoot>
            <tr>
              {onSelect && <td />}
              {columns.map((c) => (
                <td key={c.key} data-align={c.align} className={c.pin ? 'pin' : undefined}>
                  {c.total}
                </td>
              ))}
            </tr>
          </tfoot>
        )}
      </table>
    </div>
  )
}

/** Actions for the rows that are ticked. Rises from the bottom, and leaves when nothing is ticked. */
export function BulkBar({ selected, noun = 'selected', onClear, children }: { selected: ReadonlySet<unknown>; noun?: string; onClear: () => void; children: ReactNode }) {
  return (
    <AnimatePresence>
      {selected.size > 0 && (
        <motion.div className="bulk no-print" initial={{ y: 60, opacity: 0 }} animate={{ y: 0, opacity: 1 }} exit={{ y: 40, opacity: 0 }} transition={{ type: 'spring', stiffness: 460, damping: 36 }}>
          <b className="num" style={{ marginRight: 8 }}>
            {count(selected.size)} {noun}
          </b>
          {children}
          <Button kind="quiet" size="sm" icon="x" onClick={onClear}>
            Clear
          </Button>
        </motion.div>
      )}
    </AnimatePresence>
  )
}
