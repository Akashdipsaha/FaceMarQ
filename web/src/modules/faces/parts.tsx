import { useSearchParams } from 'react-router'
import type { FaceState } from '@/api/faces'
import type { Choices } from '@/api/platform'
import type { ApiError } from '@/app/api'
import { getZone, showDay } from '@/lib/dates'
import { Button, type Choice, type IconName, Note, type Tone } from '@/ui'

/** One page of a list, as the server sends it. */
export type Paged<T> = { rows: T[]; total: number }

export const plural = (n: number, one: string, many = `${one}s`) => `${n.toLocaleString('en-IN')} ${n === 1 ? one : many}`

const inZone = (t: string) => new Intl.DateTimeFormat('sv-SE', { timeZone: getZone(), dateStyle: 'short', timeStyle: 'short' }).format(new Date(t))
/** The day at the company of a moment in the server's answer. */
export const dayOf = (t: string | null | undefined) => (t ? showDay(inZone(t).slice(0, 10)) : '–')
/** "Today, 08:12" or "27 Dec 2026, 08:12". */
export const moment = (t: string | null | undefined) => {
  if (!t) return 'Never'
  const [day, time] = inZone(t).split(' ') as [string, string]
  return `${day === inZone(new Date().toISOString()).slice(0, 10) ? 'Today' : showDay(day)}, ${time}`
}

export const states: Record<FaceState, { label: string; tone: Tone; icon: IconName }> = {
  Missing: { label: 'No face yet', tone: 'miss', icon: 'scan' },
  OnWall: { label: 'Only on wall terminals', tone: 'late', icon: 'device-tablet' },
  Enrolled: { label: 'Enrolled', tone: 'ok', icon: 'check-circle' },
  Withdrawn: { label: 'Permission withdrawn', tone: 'away', icon: 'hand-palm' },
}

/** Units as an indented list. A unit whose parent the user cannot see stands at the top. */
export function unitTree(units: Choices['units'] | undefined): Choice<number>[] {
  const all = units ?? []
  const known = new Set(all.map((u) => u.id))
  const walk = (parent: number | null, depth: number): Choice<number>[] =>
    all.filter((u) => (parent == null ? u.parentId == null || !known.has(u.parentId) : u.parentId === parent)).flatMap((u) => [{ value: u.id, label: u.name, hint: u.code, depth }, ...walk(u.id, depth + 1)])
  return walk(null, 0)
}

/** Filters live in the address, so a list can be shared and found again with the back button. */
export function useAddress() {
  const [params, setParams] = useSearchParams()
  return {
    get: (k: string) => params.get(k),
    ids: (k: string) => params.getAll(k).map(Number).filter((n) => n > 0),
    set: (changes: Record<string, string | number | readonly number[] | null>) =>
      setParams(
        (before) => {
          const next = new URLSearchParams(before)
          for (const [k, v] of Object.entries(changes)) {
            next.delete(k)
            if (Array.isArray(v)) for (const x of v) next.append(k, String(x))
            else if (v != null && v !== '') next.set(k, String(v))
          }
          return next
        },
        { replace: true },
      ),
  }
}

export const Retry = ({ error, again }: { error: ApiError; again: () => void }) => (
  <Note tone="absent" action={<Button size="sm" onClick={again}>Try again</Button>}>
    {error.message}
  </Note>
)

export const base64 = async (b: Blob) => {
  const bytes = new Uint8Array(await b.arrayBuffer())
  let s = ''
  for (let i = 0; i < bytes.length; i += 8192) s += String.fromCharCode(...bytes.subarray(i, i + 8192))
  return btoa(s)
}
