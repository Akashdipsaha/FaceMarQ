import type { RequestKind, RequestState } from '@/api/requests'
import type { Choices } from '@/api/platform'
import { type Day, addDays, daysBetween, getZone, nowMinutes, showDay, showRange, today } from '@/lib/dates'
import { hhmm, type IconName, type Tone } from '@/ui'

export const KINDS: Record<RequestKind, { name: string; ask: string; help: string; icon: IconName; tone: Tone }> = {
  Leave: { name: 'Leave', ask: 'Leave', help: 'A day off or longer', icon: 'suitcase-rolling', tone: 'leave' },
  MissedPunch: { name: 'Missed punch', ask: 'Missed punch', help: 'In or out is missing', icon: 'fingerprint', tone: 'miss' },
  LateOrEarly: { name: 'Late or early', ask: 'Late or early', help: 'Have it excused', icon: 'clock-countdown', tone: 'late' },
  Duty: { name: 'Duty elsewhere', ask: 'Duty elsewhere', help: 'Tour, visit or training', icon: 'briefcase', tone: 'holiday' },
  ShiftChange: { name: 'Shift change', ask: 'Another shift', help: 'For a day or a few', icon: 'swap', tone: 'half' },
}
export const kinds = Object.keys(KINDS) as RequestKind[]

export function stateWords(state: RequestState, cancelAsked = false): { text: string; tone: Tone; icon: IconName } {
  if (cancelAsked) return { text: 'To be cancelled', tone: 'late', icon: 'arrow-counter-clockwise' }
  switch (state) {
    case 'Waiting':
      return { text: 'Waiting', tone: 'late', icon: 'hourglass-medium' }
    case 'SentBack':
      return { text: 'Question asked', tone: 'miss', icon: 'question' }
    case 'Approved':
      return { text: 'Approved', tone: 'ok', icon: 'check-circle' }
    case 'Rejected':
      return { text: 'Rejected', tone: 'absent', icon: 'x-circle' }
    case 'Withdrawn':
      return { text: 'Withdrawn', tone: 'away', icon: 'arrow-bend-up-left' }
    case 'Revoked':
      return { text: 'Taken back', tone: 'away', icon: 'arrow-counter-clockwise' }
  }
}

/** What happened to a request, as the history tells it. */
export const STEPS: Record<string, { text: string; tone: Tone; icon: IconName }> = {
  Asked: { text: 'Asked', tone: 'brand', icon: 'paper-plane-tilt' },
  Answered: { text: 'Answered', tone: 'brand', icon: 'paper-plane-tilt' },
  Approved: { text: 'Approved', tone: 'ok', icon: 'check-circle' },
  PassedOn: { text: 'Approved, on to the next', tone: 'ok', icon: 'check' },
  SentBack: { text: 'Sent back with a question', tone: 'miss', icon: 'question' },
  Rejected: { text: 'Rejected', tone: 'absent', icon: 'x-circle' },
  Withdrawn: { text: 'Withdrawn', tone: 'away', icon: 'arrow-bend-up-left' },
  CancelAsked: { text: 'Asked to cancel it', tone: 'late', icon: 'arrow-counter-clockwise' },
  Kept: { text: 'Stays as it is', tone: 'ok', icon: 'check' },
  Revoked: { text: 'Approval taken back', tone: 'away', icon: 'arrow-counter-clockwise' },
}

const nf = new Intl.NumberFormat('en-IN', { maximumFractionDigits: 1 })
export const num = (n: number | null | undefined) => (n == null ? '–' : nf.format(n))
export const days = (n: number) => (n === 1 ? '1 day' : n === 0.5 ? 'Half a day' : `${num(n)} days`)
export const peopleWord = (n: number) => (n === 1 ? '1 person' : `${num(n)} people`)
export const span = (m: number) => (m < 60 ? `${m} min` : `${Math.floor(m / 60)} h${m % 60 ? ` ${m % 60} min` : ''}`)
export const hours = (m: number | null | undefined) => (m == null ? '–' : `${Math.floor(Math.abs(m) / 60)}:${String(Math.abs(m) % 60).padStart(2, '0')}`)
export const names = (list: readonly string[], most = 2) => (list.length <= most ? list.join(' or ') : `${list.slice(0, most).join(', ')} or ${list.length - most} more`)
export const time = (at: string) => at.slice(11, 16)

/** "Sat 3 Jan", "3 to 5 Jan", with a word for the days next to today. */
export function daysWords(from: Day, to: Day) {
  const now = today()
  // near today nobody needs the year
  const near = Math.abs(daysBetween(now, from)) < 200 && Math.abs(daysBetween(now, to)) < 200
  if (from !== to) return near ? `${from.slice(0, 7) === to.slice(0, 7) ? Number(from.slice(8)) : showDay(from, 'short')} to ${showDay(to, 'short')}` : showRange(from, to)
  return from === now ? 'Today' : from === addDays(now, 1) ? 'Tomorrow' : from === addDays(now, -1) ? 'Yesterday' : `${showDay(from, 'weekday')} ${showDay(from, near ? 'short' : 'normal')}`
}

/** A moment from the server, in the company's time: "Today 09:15", "12 Dec, 09:15". */
export function when(at: string) {
  const local = new Date(at)
  const d = new Intl.DateTimeFormat('en-CA', { timeZone: getZone() }).format(local)
  const now = today()
  return `${d === now ? 'Today' : d === addDays(now, -1) ? 'Yesterday' : showDay(d, d.slice(0, 4) === now.slice(0, 4) ? 'short' : 'normal')}, ${hhmm(nowMinutes(local))}`
}
/** How long something waits: "3 days". */
export function since(at: string) {
  const minutes = Math.max(0, (Date.now() - Date.parse(at)) / 60_000)
  return minutes < 60 ? 'Just now' : minutes < 1440 ? `${Math.floor(minutes / 60)} h` : minutes < 2880 ? '1 day' : `${Math.floor(minutes / 1440)} days`
}

/** Minutes after midnight of `day`; more than 1440 on the morning after. */
export const minutesOf = (day: Day, at: string) => daysBetween(day, at.slice(0, 10)) * 1440 + Number(at.slice(11, 13)) * 60 + Number(at.slice(14, 16))
export const isNight = (start: number | null | undefined, end: number | null | undefined) => start != null && end != null && start !== 0 && end <= start
export const shiftHours = (s: { startsAt: number; endsAt: number; timed?: boolean }) => (s.timed === false ? 'Flexible hours' : `${hhmm(s.startsAt)} to ${hhmm(s.endsAt)}`)

/** Units in the order of the tree, indented. */
export function unitTree(units: Choices['units'] | undefined) {
  const all = units ?? []
  const known = new Set(all.map((u) => u.id))
  const out: { value: number; label: string; depth: number }[] = []
  const walk = (parent: number | null, depth: number) => {
    for (const u of all) if (parent == null ? u.parentId == null || !known.has(u.parentId) : u.parentId === parent) out.push({ value: u.id, label: u.name, depth }), walk(u.id, depth + 1)
  }
  walk(null, 0)
  return out
}
