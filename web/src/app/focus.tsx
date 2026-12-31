import { useEffect, useMemo, useRef } from 'react'
import { useLocation, useNavigate } from 'react-router'
import { type Choice, Combobox } from '@/ui'
import { useChoices } from './api'
import { setFocus, useFocus } from './focus-store'

/** The choices for the filters of a list: only units below the chosen one. Forms use `useChoices`, they need all. */
export function useListChoices() {
  const all = useChoices()
  const focus = useFocus()
  return useMemo(() => {
    if (!all || !focus || !all.units.some((u) => u.id === focus)) return all
    const seen = new Set([focus])
    for (let n = 0; n !== seen.size; ) {
      n = seen.size
      for (const u of all.units) if (u.parentId != null && seen.has(u.parentId)) seen.add(u.id)
    }
    return { ...all, units: all.units.filter((u) => seen.has(u.id)) }
  }, [all, focus])
}

/** Works on all companies, or on one of them, or on one unit. */
export function FocusSwitch() {
  const units = useChoices()?.units
  const focus = useFocus()
  const go = useNavigate()
  const inside = useListChoices()?.units
  const { pathname, search } = useLocation()
  const gone = !!units && !!focus && !units.some((u) => u.id === focus)
  useEffect(() => {
    if (gone) setFocus(0)
  }, [gone])
  // An address may name a unit outside the chosen one. After a switch that is an old filter, which goes. Otherwise somebody
  // followed a link or opened a bookmark: then the address counts.
  const was = useRef(focus)
  useEffect(() => {
    if (!inside) return
    const switched = was.current !== focus
    was.current = focus
    const q = new URLSearchParams(search)
    if (!focus || !q.getAll('unit').some((id) => !inside.some((u) => String(u.id) === id))) return
    if (!switched) return setFocus(0)
    for (const k of ['unit', 'page']) q.delete(k)
    void go({ pathname, search: q.toString() }, { replace: true })
  }, [focus, search, pathname, inside])
  const options = useMemo(() => {
    const known = new Set(units?.map((u) => u.id))
    const top = (units ?? []).filter((u) => u.parentId == null || !known.has(u.parentId))
    const out: Choice<number>[] = [{ value: 0, label: top.length > 1 ? 'All companies' : 'All units' }]
    const walk = (list: typeof top, depth: number) => {
      for (const u of list) {
        out.push({ value: u.id, label: u.name, depth })
        walk(units!.filter((x) => x.parentId === u.id), depth + 1)
      }
    }
    walk(top, 0)
    return out
  }, [units])
  if (!units || units.length < 2) return null
  return (
    <div className="focus-switch" data-on={focus ? '' : undefined}>
      <Combobox
        aria-label="Show"
        icon="buildings"
        options={options}
        value={focus}
        onChange={(v) => {
          // filters of the old choice would hide everything in the new one
          const q = new URLSearchParams(search)
          for (const k of ['unit', 'page']) q.delete(k)
          void go({ pathname, search: q.toString() }, { replace: true })
          setFocus(v ?? 0)
        }}
      />
    </div>
  )
}
