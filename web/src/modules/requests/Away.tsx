import type { CSSProperties } from 'react'
import type { AwayBar, AwayLine, AwayMonth } from '@/api/requests'
import { file } from '@/app/api'
import { type Day, addMonths, daysBetween, eachDay, firstOf, lastOf, monthOf, showDay, showMonth, today, weekday } from '@/lib/dates'
import { Button, Empty, Legend, MonthStepper, Note, Panel, Person, Skeleton } from '@/ui'
import { Filters, useAddress, useFilters, usePages } from './parts'
import { daysWords, peopleWord } from './words'

const toneOf = (b: AwayBar) => (b.kind === 'Duty' ? 'holiday' : 'leave')

/** A month as lanes: one line per person, one bar per absence. */
export function Away({ onOpen }: { onOpen: (request: number) => void }) {
  const a = useAddress()
  const filters = useFilters()
  const month = /^\d{4}-\d{2}$/.test(a.get('month') ?? '') ? a.get('month')! : monthOf(today())
  const list = usePages<AwayMonth>('requests/leave/away', { month, ...filters })
  const all = eachDay(firstOf(month), lastOf(month))
  const holidays = new Map(list.first?.holidays.map((h) => [h.date, h.name]))
  const now = today()
  const most = Math.max(1, ...(list.first?.counts ?? []))
  const some = filters.q || filters.unit.length || filters.department.length
  const kindOf = (d: Day) => (d === now ? 'now' : holidays.has(d) ? 'holiday' : weekday(d) === 0 ? 'rest' : undefined)
  const style = { '--days': all.length } as CSSProperties

  return (
    <>
      <div className="rq-bar">
        <Filters />
        <MonthStepper value={month} onChange={(m) => a.set({ month: m === monthOf(now) ? null : m })} max={addMonths(monthOf(now), 12)} />
      </div>
      {list.error ? (
        <Note tone="absent" action={<Button size="sm" onClick={list.again}>Try again</Button>}>
          {list.error.message}
        </Note>
      ) : (
        <Panel flush>
          <div className={`rq-lanes${list.stale ? ' stale' : ''}`} style={style} role="table" aria-label={`Who is away in ${showMonth(month)}`} aria-busy={list.loading}>
            <div className="rq-lane rq-lane-head" role="row">
              <div className="rq-lane-who" role="columnheader">
                Away on each day
              </div>
              <div className="rq-lane-days">
                {all.map((d, i) => {
                  const n = list.first?.counts[i] ?? 0
                  return (
                    <div key={d} data-kind={kindOf(d)} title={[showDay(d, 'full'), holidays.get(d), n ? `${peopleWord(n)} away` : ''].filter(Boolean).join(', ')}>
                      <small>{showDay(d, 'weekday').slice(0, 2)}</small>
                      <b className="num">{Number(d.slice(8))}</b>
                      <span className="rq-count num" data-some={n > 0 || undefined} style={{ '--share': n / most } as CSSProperties}>
                        {n || ''}
                      </span>
                    </div>
                  )
                })}
              </div>
            </div>
            {list.loading &&
              Array.from({ length: 7 }, (_, i) => (
                <div key={i} className="rq-lane" aria-hidden>
                  <div className="rq-lane-who">
                    <Skeleton w="70%" h={14} />
                  </div>
                  <div className="rq-lane-days" />
                </div>
              ))}
            {list.rows?.map((r) => (
              <Lane key={r.employeeId} row={r} first={firstOf(month)} last={lastOf(month)} days={all} kindOf={kindOf} onOpen={onOpen} />
            ))}
          </div>
          {/* the same on a phone, where thirty columns are of no use */}
          <ul className="rq-away-list">
            {list.rows?.map((r) => (
              <li key={r.employeeId}>
                <Person name={r.name} sub={[r.empNo, r.unit].join(' · ')} src={file(r.photoId)} />
                {r.bars.map((b) => (
                  <button key={b.requestId} type="button" className="rq-away" data-tone={toneOf(b)} data-waiting={b.waiting || undefined} onClick={() => onOpen(b.requestId)}>
                    <b>{b.what}</b>
                    <span>{daysWords(b.firstDay, b.lastDay)}</span>
                    {b.waiting && <small>Waiting</small>}
                  </button>
                ))}
              </li>
            ))}
          </ul>
          {list.rows && !list.rows.length && (
            <Empty icon="calendar-check" title={some ? 'Nobody matches' : `Nobody is away in ${showMonth(month)}`}>
              {some ? 'Remove a filter, or look at another month.' : 'Approved leave and duty elsewhere appear here, and requests that still wait.'}
            </Empty>
          )}
          {!list.complete && !list.loading && (
            <div className="rq-more">
              <Button kind="quiet" onClick={list.more}>
                Show more people
              </Button>
            </div>
          )}
          <div className="rq-foot">
            <Legend items={[{ label: 'Leave', tone: 'leave' }, { label: 'Duty elsewhere', tone: 'holiday' }]} />
            <span className="legend">
              <span>
                <i className="rq-hatch" />
                Waiting for a decision
              </span>
            </span>
            <span className="grow" />
            <span className="muted sm num">{list.total == null ? '' : peopleWord(list.total)}</span>
          </div>
        </Panel>
      )}
    </>
  )
}

function Lane({ row: r, first, last, days, kindOf, onOpen }: { row: AwayLine; first: Day; last: Day; days: Day[]; kindOf: (d: Day) => string | undefined; onOpen: (id: number) => void }) {
  return (
    <div className="rq-lane" role="row">
      <div className="rq-lane-who" role="rowheader">
        <Person name={r.name} sub={[r.empNo, r.unit].join(' · ')} src={file(r.photoId)} size={30} />
      </div>
      <div className="rq-lane-days">
        {days.map((d) => (
          <i key={d} data-kind={kindOf(d)} style={{ gridColumn: Number(d.slice(8)) }} />
        ))}
        {r.bars.map((b) => {
          const [from, to] = [b.firstDay < first ? first : b.firstDay, b.lastDay > last ? last : b.lastDay]
          const length = daysBetween(from, to) + 1
          const text = `${b.what}, ${daysWords(b.firstDay, b.lastDay)}${b.halfDay ? ', half a day' : ''}${b.waiting ? ', waiting for a decision' : ''}`
          return (
            <button
              key={b.requestId}
              type="button"
              className="rq-span"
              data-tone={toneOf(b)}
              data-waiting={b.waiting || undefined}
              data-half={b.halfDay || undefined}
              data-from={b.firstDay < from || undefined}
              data-to={b.lastDay > to || undefined}
              style={{ gridColumn: `${Number(from.slice(8))} / span ${length}` }}
              title={text}
              aria-label={`${r.name}: ${text}`}
              onClick={() => onOpen(b.requestId)}
            >
              {length > 5 ? b.what : b.code}
            </button>
          )
        })}
      </div>
    </div>
  )
}
