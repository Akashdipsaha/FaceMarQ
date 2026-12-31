import { useDeferredValue, useEffect, useMemo, useState } from 'react'
import { useNavigate } from 'react-router'
import type { PersonChoice } from '@/api/platform'
import { Avatar, Dialog, Empty, Icon, type IconName, TextField } from '@/ui'
import { file, useApi } from './api'
import { type Area, areas, menuOf, screensFor } from './screens'
import { useSession } from './session'

type Hit = { key: string; title: string; where: string; to: string; icon?: IconName; photo?: string | null }

/** Ctrl K: finds pages and people. Knows other common names for them too. */
export function Finder({ onClose }: { onClose: () => void }) {
  const me = useSession()
  const { can } = me
  const go = useNavigate()
  const [q, setQ] = useState('')
  const [at, setAt] = useState(0)
  const text = useDeferredValue(q.trim().toLowerCase())
  const people = useApi<PersonChoice[]>(text.length > 1 && can('people.view') ? 'choices/people' : null, { q: text }, { keep: false }).data

  const hits = useMemo<Hit[]>(() => {
    const words = text.split(/\s+/).filter(Boolean)
    const mine = screensFor(me)
    const pages = (Object.keys(areas) as Area[])
      .flatMap(menuOf)
      .filter((s) => mine.includes(s))
      .map((s) => ({ s, title: s.title.toLowerCase(), all: `${s.title} ${areas[s.area].title} ${s.words ?? ''}`.toLowerCase() }))
      .filter((x) => words.every((w) => x.all.includes(w)))
      .sort((a, b) => Number(b.title.startsWith(text)) - Number(a.title.startsWith(text)))
      .slice(0, text ? 7 : 9)
      .map(({ s }) => ({ key: s.path, title: s.title, where: areas[s.area].title, to: `/${s.path}`, icon: areas[s.area].icon }))
    return [...pages, ...(people ?? []).slice(0, 8).map((p) => ({ key: `p${p.id}`, title: p.name, where: `${p.empNo} · ${p.unit}`, to: `/people/${p.id}`, photo: p.photoId }))]
  }, [text, people, me])
  useEffect(() => setAt(0), [text])

  const open = (h: Hit | undefined) => {
    if (!h) return
    onClose()
    void go(h.to)
  }
  return (
    <Dialog open onClose={onClose} title="Go to" width={600} dirty={false} onSubmit={() => open(hits[at])}>
      <div
        className="stack"
        style={{ gap: 12 }}
        onKeyDown={(e) => {
          const step = e.key === 'ArrowDown' ? 1 : e.key === 'ArrowUp' ? -1 : 0
          if (!step || !hits.length) return
          e.preventDefault()
          setAt((at + step + hits.length) % hits.length)
        }}
      >
        <TextField aria-label="Search" icon="magnifying-glass" value={q} onChange={setQ} placeholder="A page, a name or an employee number" autoFocus autoComplete="off" />
        <div className="finder-list" role="listbox" aria-label="Results">
          {hits.map((h, i) => (
            <button key={h.key} type="button" role="option" aria-selected={i === at} data-active={i === at || undefined} onPointerMove={() => setAt(i)} onClick={() => open(h)}>
              {h.icon ? <Icon name={h.icon} /> : <Avatar name={h.title} src={file(h.photo)} size={28} />}
              <span>{h.title}</span>
              <span className="where">{h.where}</span>
            </button>
          ))}
          {!hits.length && (
            <Empty icon="magnifying-glass" title="Nothing found">
              Try part of a name, an employee number or another word for the page.
            </Empty>
          )}
        </div>
      </div>
    </Dialog>
  )
}
