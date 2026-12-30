import type { DocumentKind, HoursMode, LeavingReason, PersonRow, RuleInput } from '@/api/people'
import type { Choices } from '@/api/platform'
import { addDays, type Day, firstOf, lastOf, monthOf, showDay, today, weekday, weekStart } from '@/lib/dates'
import { type Choice, hhmm, type Tone } from '@/ui'

export const reasons: Record<LeavingReason, string> = { Retired: 'Retired', Resigned: 'Resigned', Death: 'Death', VoluntaryRetirement: 'Voluntary retirement', ContractEnded: 'Contract ended', Inactive: 'Inactive', ValidityOver: 'Validity over' }
export const documents: Record<DocumentKind, string> = { PoliceCheck: 'Police verification', Medical: 'Medical check', Training: 'Safety training', GatePass: 'Gate pass', Contract: 'Contract', Licence: 'Licence', Other: 'Other document' }
export const hours: Record<HoursMode, { label: string; help: string }> = {
  FirstInToLastOut: { label: 'First in to last out', help: 'Breaks are not taken off.' },
  EveryPair: { label: 'Every in and out', help: 'Each stretch between in and out is added up, so breaks are taken off.' },
  FirstToLastPunch: { label: 'First to last punch', help: 'From the first punch to the last, whatever their direction.' },
}
export const options = <T extends string>(words: Record<T, string>) => (Object.keys(words) as T[]).map((value) => ({ value, label: words[value] }))
export const people = (n: number) => `${n.toLocaleString('en-IN')} ${n === 1 ? 'person' : 'people'}`

/* ------------------------------------------------------------- weekly offs */

export const weekdays = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday']
export const weeks = [
  { key: '1', label: '1st' },
  { key: '2', label: '2nd' },
  { key: '3', label: '3rd' },
  { key: '4', label: '4th' },
  { key: '5', label: '5th' },
  { key: 'L', label: 'Last' },
]
const and = (list: string[]) => (list.length < 2 ? (list[0] ?? '') : `${list.slice(0, -1).join(', ')} and ${list[list.length - 1]}`)

/** "7;2:6" as a set of its parts. The server keeps weekly offs in this form. */
export const restSet = (text: string | null | undefined) => new Set((text ?? '').split(';').filter(Boolean))

/** "Sundays off, 2nd and 4th Saturday off". */
export function restWords(text: string | null | undefined): string {
  const set = restSet(text)
  const every = weekdays.filter((_, i) => set.has(String(i + 1)))
  const some = weekdays.flatMap((name, i) => {
    const on = [...weeks, { key: '6', label: '6th' }].filter((w) => set.has(`${w.key}:${i + 1}`)).map((w) => w.label.toLowerCase())
    return on.length ? [`${and(on)} ${name} off`] : []
  })
  const all = [...(every.length ? [`${and(every.map((d) => `${d}s`))} off`] : []), ...some]
  return all.length ? all.join(', ') : 'no weekly off'
}

/** The same count as on the server: "2nd" is the second row of a calendar that starts on Monday. */
export function isRest(text: string | null | undefined, d: Day): boolean {
  const set = restSet(text)
  const day = weekday(d) || 7
  const row = Math.round((Date.parse(weekStart(d)) - Date.parse(weekStart(firstOf(monthOf(d))))) / 604_800_000) + 1
  return set.has(String(day)) || set.has(`${row}:${day}`) || (set.has(`L:${day}`) && addDays(d, 7) > lastOf(monthOf(d)))
}

/* ----------------------------------------------------------- working rules */

type RuleLike = Pick<RuleInput, 'mode' | 'shiftId' | 'autoGroupId' | 'rest'>
type Named = { shiftName?: string | null; shiftCode?: string | null; startsAt?: number | null; endsAt?: number | null; autoGroup?: string | null }

/** "General shift, 09:30 to 18:00". */
export function shiftWords(r: Pick<RuleLike, 'mode' | 'shiftId' | 'autoGroupId'> & Named, choices?: Choices): string {
  if (r.mode === 'Flexible') return 'Flexible hours'
  if (r.mode === 'Auto') {
    const name = r.autoGroup ?? choices?.autoGroups.find((g) => g.id === r.autoGroupId)?.name
    return name ? `Automatic shifts (${name})` : 'Automatic shifts'
  }
  const known = choices?.shifts.find((s) => s.id === r.shiftId)
  const name = r.shiftName ?? known?.name
  const [from, to] = [r.startsAt ?? (known?.timed ? known.startsAt : null), r.endsAt ?? (known?.timed ? known.endsAt : null)]
  return name ? `${name} shift${from != null && to != null ? `, ${hhmm(from)} to ${hhmm(to)}` : ''}` : 'No shift chosen yet'
}
export const ruleWords = (r: RuleLike & Named, choices?: Choices) => `${shiftWords(r, choices)}, ${restWords(r.rest)}`

export const newRule: RuleInput = { since: null, mode: 'Fixed', shiftId: null, autoGroupId: null, rest: '7', holidayGroupId: null, hours: 'FirstInToLastOut', lateApplies: true, overtimeApplies: false, onePunchIsEnough: false, earlyArrivalCounts: false, replaces: null }

/* ------------------------------------------------------------------- lists */

/** Long lists scroll inside a pane on a big screen. On a phone they scroll with the page, so a finger never gets caught between the two. */
export const paneHeight = (height: string) => (window.matchMedia('(max-width: 720px)').matches ? undefined : height)

/** Units as an indented tree. A unit whose parent is not visible stands at the top. */
export function unitOptions(units: Choices['units'] | undefined): Choice<number>[] {
  const all = units ?? []
  const known = new Set(all.map((u) => u.id))
  const below = (parent: number | null, depth: number): Choice<number>[] =>
    all.filter((u) => (parent == null ? u.parentId == null || !known.has(u.parentId) : u.parentId === parent)).flatMap((u) => [{ value: u.id, label: u.name, hint: u.code, depth }, ...below(u.id, depth + 1)])
  return below(null, 0)
}
export const itemOptions = (list: { id: number; name: string; code: string | null }[] | undefined): Choice<number>[] => (list ?? []).map((c) => ({ value: c.id, label: c.name, hint: c.code ?? undefined }))

/* ------------------------------------------------------------------ people */

/** Left, blocked, leaving soon or active, in that order. */
export function stateOf(p: PersonRow): { label: string; tone?: Tone } {
  const now = today()
  if (p.state === 'Left') return { label: `Left ${showDay(p.leftOn, p.leftOn?.slice(0, 4) === now.slice(0, 4) ? 'short' : 'normal')}`, tone: 'away' }
  if (p.blockedFrom && (!p.blockedUntil || p.blockedUntil >= now)) return p.blockedFrom > now ? { label: `Blocked from ${showDay(p.blockedFrom, 'short')}`, tone: 'late' } : { label: 'Blocked', tone: 'absent' }
  if (p.leftOn) return { label: `Last day ${showDay(p.leftOn, 'short')}`, tone: 'late' }
  if (p.joinDate && p.joinDate > now) return { label: `Joins ${showDay(p.joinDate, 'short')}`, tone: 'holiday' }
  return { label: 'Active', tone: 'ok' }
}

/** "Today 08:02", "Yesterday 17:40", "12 Dec 08:01". */
export function whenWords(at: string | null): string {
  if (!at) return 'Never'
  const [d, time] = [at.slice(0, 10), at.slice(11, 16)]
  const now = today()
  return `${d === now ? 'Today' : d === addDays(now, -1) ? 'Yesterday' : showDay(d, d.slice(0, 4) === now.slice(0, 4) ? 'short' : 'normal')} ${time}`
}

/** Full years between two days. */
export const yearsBetween = (from: Day, to: Day) => Number(to.slice(0, 4)) - Number(from.slice(0, 4)) - (to.slice(5) < from.slice(5) ? 1 : 0)
export const age = (from: Day | null) => (from && from <= today() ? yearsBetween(from, today()) : null)

export function untilWords(until: Day): { label: string; tone: Tone } {
  const left = Math.round((Date.parse(until) - Date.parse(today())) / 86_400_000)
  return left < 0 ? { label: 'Ended', tone: 'absent' } : left === 0 ? { label: 'Ends today', tone: 'absent' } : left <= 30 ? { label: `${left} ${left === 1 ? 'day' : 'days'} left`, tone: 'late' } : { label: 'Valid', tone: 'ok' }
}
