import { useMemo, useState } from 'react'
import type { InsideList, InsidePerson } from '@/api/today'
import { file, useApi } from '@/app/api'
import { showDay } from '@/lib/dates'
import { Button, Checkbox, Empty, Meter, Note, Page, Panel, Person, Search, Skeleton, confirm, count } from '@/ui'
import { UnitFilter, people, time, useAddress, when } from './parts.tsx'

/** A list that stands still while people are ticked off. It stays in this tab, also after a reload. */
type RollCall = { list: InsideList; found: number[] }
const KEY = 'fm-roll-call'
const stored = (): RollCall | null => {
  try {
    return JSON.parse(sessionStorage.getItem(KEY) ?? 'null') as RollCall | null
  } catch {
    return null
  }
}

export default function Inside() {
  const a = useAddress()
  const [roll, setRoll] = useState(stored)
  const { data, error, refetch, isFetching } = useApi<InsideList>(roll ? null : 'today/inside/people', { unit: a.units }, { every: 60_000 })
  const [q, setQ] = useState('')
  const [missing, setMissing] = useState(false)
  const keep = (r: RollCall | null) => {
    setRoll(r)
    if (r) sessionStorage.setItem(KEY, JSON.stringify(r))
    else sessionStorage.removeItem(KEY)
  }
  const list = roll?.list ?? data
  const found = useMemo(() => new Set(roll?.found), [roll])
  const shown = list?.people.filter((p) => (!missing || !found.has(p.employeeId)) && `${p.name} ${p.empNo} ${p.department ?? ''}`.toLowerCase().includes(q.trim().toLowerCase()))
  const units = useMemo(() => {
    const by = new Map<number, { name: string; people: InsidePerson[] }>()
    for (const p of shown ?? []) (by.get(p.unitId) ?? by.set(p.unitId, { name: p.unit, people: [] }).get(p.unitId)!).people.push(p)
    return [...by.entries()]
  }, [shown])
  const tick = (id: number) => roll && keep({ ...roll, found: found.has(id) ? roll.found.filter((x) => x !== id) : [...roll.found, id] })
  const total = list?.people.length ?? 0

  return (
    <Page
      title={roll ? 'Roll call' : 'Who is inside'}
      lead={list ? `${people(total)} came in and ${total === 1 ? 'has' : 'have'} not gone out, as of ${time(list.asOf)} on ${showDay(list.asOf)}.` : 'Whoever came in and has not gone out.'}
      actions={
        roll ? (
          <>
            <Button icon="printer" onClick={() => window.print()}>
              Print
            </Button>
            <Button
              kind="primary"
              onClick={async () => {
                const open = total - found.size
                if (open === 0 || (await confirm({ title: 'End the roll call?', body: `${people(open)} ${open === 1 ? 'is' : 'are'} not ticked yet. The ticks are not kept.`, action: 'End roll call', danger: true }))) {
                  keep(null)
                  setMissing(false)
                }
              }}
            >
              End roll call
            </Button>
          </>
        ) : (
          <>
            <UnitFilter />
            <Button icon="printer" disabled={!total} onClick={() => window.print()}>
              Print
            </Button>
            <Button kind="primary" icon="list-checks" disabled={!total} onClick={() => data && keep({ list: data, found: [] })}>
              Start roll call
            </Button>
          </>
        )
      }
    >
      {list && !list.complete && <Note>You see the people of your units only. Others may be in the same buildings.</Note>}
      {roll && (
        <section className="panel td-roll" aria-live="polite">
          <b className="num">
            {count(found.size)} of {count(total)}
          </b>
          <span className="grow">
            <Meter label="Accounted for" value={found.size} max={total} tone="ok" />
          </span>
          <span className="muted">{found.size === total ? 'Everybody is accounted for' : `${people(total - found.size)} missing`}</span>
        </section>
      )}
      <div className="filters no-print">
        <Search size="sm" value={q} onChange={setQ} placeholder="Name, number or department" width={260} />
        {roll && (
          <Checkbox checked={missing} onChange={setMissing}>
            Only missing
          </Checkbox>
        )}
        {!roll && (
          <Button size="sm" kind="quiet" icon="arrow-clockwise" busy={isFetching} onClick={() => void refetch()}>
            Update
          </Button>
        )}
      </div>
      {error && !list ? (
        <Note tone="absent">{error.message}</Note>
      ) : !list ? (
        <Panel>
          <div className="td-people">
            {Array.from({ length: 12 }, (_, i) => (
              <Skeleton key={i} h={46} r={10} />
            ))}
          </div>
        </Panel>
      ) : !units.length ? (
        <Panel>
          <Empty icon={q ? 'magnifying-glass' : missing ? 'check-circle' : 'factory'} title={q ? 'Nobody matches' : missing ? 'Nobody is missing' : 'Nobody is inside'}>
            {q ? 'Try a shorter word.' : missing ? 'Everybody on the list is ticked.' : 'The last punch of everybody was on the way out.'}
          </Empty>
        </Panel>
      ) : (
        units.map(([id, u]) => (
          <Panel key={id} title={u.name} sub={people(u.people.length)}>
            <ul className="td-people">
              {u.people.map((p) => (
                <li key={p.employeeId} data-found={found.has(p.employeeId) || undefined}>
                  {roll && <Checkbox checked={found.has(p.employeeId)} aria-label={`${p.name} is here`} onChange={() => tick(p.employeeId)} />}
                  <button type="button" className="td-person" disabled={!roll} tabIndex={-1} onClick={() => tick(p.employeeId)}>
                    <Person name={p.name} sub={[p.empNo, p.department].filter(Boolean).join(', ')} src={file(p.photoId)} size={38} />
                    <span className="td-since">
                      <span className="num nowrap">{when(p.since)}</span>
                      {p.phone && <span className="num nowrap">{p.phone}</span>}
                    </span>
                  </button>
                </li>
              ))}
            </ul>
          </Panel>
        ))
      )}
    </Page>
  )
}
