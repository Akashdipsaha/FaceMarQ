import type { JobKind, JobState, PlaceOnTerminal, SendResult, TerminalFamily, TerminalMode, TerminalRow, TerminalState } from '@/api/terminals'
import type { Choices } from '@/api/platform'
import { getZone, showDay, today } from '@/lib/dates'
import { type Choice, type IconName, type Tone, count } from '@/ui'

type Look = { label: string; tone?: Tone; icon: IconName }

export const states: Record<TerminalState, Look> = {
  Online: { label: 'Online', tone: 'ok', icon: 'wifi-high' },
  Quiet: { label: 'Quiet', tone: 'late', icon: 'hourglass' },
  Offline: { label: 'Offline', tone: 'absent', icon: 'wifi-slash' },
  Never: { label: 'Not connected yet', tone: 'away', icon: 'plugs' },
  Retired: { label: 'Retired', icon: 'archive' },
}
export const families: Record<TerminalFamily, { label: string; hint: string; icon: IconName }> = {
  Fa: { label: 'Classic face terminal (FA)', hint: 'Hanvon FaceID and FaceGo, for example FT200W and F710X. Faces enrolled on one can be copied to the others.', icon: 'user-focus' },
  Vf: { label: 'Newer face terminal (VF)', hint: 'Newer Hanvon models, for example VF100X. A clear profile photo is enough to send a face.', icon: 'device-mobile' },
  Kiosk: { label: 'Tablet, phone or PC', hint: 'Any device with a camera and a browser becomes a FaceMarQ terminal.', icon: 'device-tablet' },
}
export const familyShort: Record<TerminalFamily, string> = { Fa: 'FA', Vf: 'VF', Kiosk: 'FaceMarQ' }
export const modes: { value: TerminalMode; label: string }[] = [
  { value: 'Automatic', label: 'In and out' },
  { value: 'In', label: 'Entrance only' },
  { value: 'Out', label: 'Exit only' },
]

export const kinds: Record<JobKind, { label: string; icon: IconName }> = {
  SendFace: { label: 'Send face', icon: 'user-focus' },
  SendPerson: { label: 'Send name', icon: 'user' },
  RemovePerson: { label: 'Remove from terminal', icon: 'user-minus' },
  Enrol: { label: 'Take face at the terminal', icon: 'camera' },
  FetchFace: { label: 'Fetch face', icon: 'download-simple' },
  ReadPunches: { label: 'Read punches again', icon: 'clock-clockwise' },
  RemoveManagers: { label: 'Remove managers', icon: 'key' },
  SetClock: { label: 'Set clock', icon: 'clock' },
  ReadInfo: { label: 'Read info', icon: 'info' },
}
/** What a finished job means, for those that bring nothing else back. */
export const finished: Partial<Record<JobKind, string>> = {
  SendFace: 'The face is on the terminal',
  SendPerson: 'The name is on the terminal',
  RemovePerson: 'No longer on the terminal',
  Enrol: 'The face was taken at the terminal',
  FetchFace: 'The face is stored here',
  ReadInfo: 'Clock, memory and people were read',
}
export const jobStates: Record<JobState, Look> = {
  Waiting: { label: 'Waiting', tone: 'away', icon: 'hourglass' },
  Sent: { label: 'On the terminal', tone: 'brand', icon: 'paper-plane-tilt' },
  Done: { label: 'Done', tone: 'ok', icon: 'check-circle' },
  Failed: { label: 'Failed', tone: 'absent', icon: 'x-circle' },
  Cancelled: { label: 'Cancelled', icon: 'prohibit' },
}

/** In the order of the filter: what is right first, then what needs a look. */
export const places: Record<PlaceOnTerminal, Look & { why: string }> = {
  Ready: { label: 'Ready', tone: 'ok', icon: 'check-circle', why: 'Can punch here.' },
  NoFace: { label: 'Without face', tone: 'late', icon: 'warning', why: 'The terminal knows the name but no face, so it cannot recognise the person.' },
  Waiting: { label: 'On the way', tone: 'away', icon: 'hourglass', why: 'Will be sent as soon as the terminal calls in.' },
  Missing: { label: 'Missing', tone: 'miss', icon: 'warning-circle', why: 'Should be here and is not.' },
  Failed: { label: 'Failed', tone: 'absent', icon: 'x-circle', why: 'The terminal refused.' },
  Extra: { label: 'Should not be here', tone: 'late', icon: 'user-minus', why: 'Has left, is blocked or belongs to a unit that does not punch here.' },
  Removing: { label: 'Being removed', tone: 'away', icon: 'hourglass', why: 'Goes as soon as the terminal calls in.' },
  LeftOut: { label: 'Kept off', icon: 'prohibit', why: 'Was taken off this terminal by hand and is not sent by itself.' },
}

/* --------------------------------------------------------------------- time */

const clock = (d: Date, seconds = false) => new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit', second: seconds ? '2-digit' : undefined, timeZone: getZone() }).format(d)
const dayOf = (d: Date) => new Intl.DateTimeFormat('en-CA', { timeZone: getZone() }).format(d)

/** A moment: "14:05" today, else "26 Dec 14:05". */
export function moment(at: string | null | undefined, seconds = false) {
  if (!at) return '–'
  const d = new Date(at)
  const day = dayOf(d)
  return day === today() ? clock(d, seconds) : `${showDay(day, 'short')} ${clock(d, seconds)}`
}
/** A time as the terminal wrote it, already in local time. */
export const local = (at: string | null | undefined) => (!at ? '–' : at.slice(0, 10) === today() ? at.slice(11, 16) : `${showDay(at.slice(0, 10), 'short')} ${at.slice(11, 16)}`)

export function span(seconds: number) {
  const s = Math.abs(Math.round(seconds))
  const say = (n: number, word: string) => `${n} ${word}${n === 1 ? '' : 's'}`
  return s < 90 ? say(s, 'second') : s < 5400 ? say(Math.round(s / 60), 'minute') : s < 129_600 ? say(Math.round(s / 3600), 'hour') : say(Math.round(s / 86_400), 'day')
}

export function since(t: TerminalRow) {
  if (t.state === 'Never') return t.lastSeen ? 'Still reports to the old system' : 'Waiting for its first contact'
  if (t.state === 'Retired') return `Since ${moment(t.retiredAt)}`
  if (!t.lastSeen) return ''
  const silent = (Date.now() - Date.parse(t.lastSeen)) / 1000
  return t.state === 'Online' ? (silent < 60 ? 'Called in just now' : `Called in ${span(silent)} ago`) : `Silent since ${moment(t.lastSeen)}`
}

/** Ten minutes and more: punches are kept aside. */
export const clockWrong = (t: TerminalRow) => t.clockOffset != null && Math.abs(t.clockOffset) > 600
/** From two minutes on it makes people late or early, although the punches still count. */
export const clockOff = (t: TerminalRow) => t.clockOffset != null && Math.abs(t.clockOffset) >= 120
export function clockWords(offset: number | null) {
  if (offset == null) return 'Not read yet'
  return Math.abs(offset) < 60 ? 'Right' : `${span(offset)} ${offset < 0 ? 'behind' : 'ahead'}`
}

/** The one thing to look at first, worst first. Null: all is well. */
export function needs(t: TerminalRow): { text: string; icon: IconName; tone?: Tone } | null {
  const all: { text: string; icon: IconName; tone?: Tone }[] = []
  if (t.state === 'Offline' && t.contact) all.push({ text: `Call ${t.contact}${t.contactPhone ? `, ${t.contactPhone}` : ''}`, icon: 'phone' })
  if (clockOff(t)) all.push({ text: `The clock is ${clockWords(t.clockOffset)}`, icon: 'warning', tone: 'late' })
  if (t.failedJobs) all.push({ text: `${plural(t.failedJobs, 'job')} failed`, icon: 'x-circle', tone: 'absent' })
  if (t.extra) all.push({ text: `${plural(t.extra, 'person', 'people')} should not be on it`, icon: 'user-minus', tone: 'late' })
  if (t.missing) all.push({ text: `${plural(t.missing, 'person is', 'people are')} missing`, icon: 'warning-circle', tone: 'miss' })
  if (t.noFace) all.push({ text: `${plural(t.noFace, 'person has', 'people have')} no face here`, icon: 'warning', tone: 'late' })
  if (!all.length) return t.state === 'Offline' ? { text: 'No contact is set for this terminal', icon: 'info' } : t.state === 'Never' ? { text: 'Enter the server address on the device', icon: 'info' } : null
  return all.length === 1 ? all[0]! : { ...all[0]!, text: `${all[0]!.text}, and ${all.length - 1} more` }
}

/* -------------------------------------------------------------------- others */

export const people = (n: number) => `${count(n)} ${n === 1 ? 'person' : 'people'}`
export const plural = (n: number, one: string, more = `${one}s`) => `${count(n)} ${n === 1 ? one : more}`

export function sentWords(r: SendResult) {
  if (r.jobs === 0) return 'Nothing to do: everything is already on its way.'
  const extra = [r.withoutFace > 0 && `${people(r.withoutFace)} without a stored face ${r.withoutFace === 1 ? 'goes' : 'go'} by name only`, r.withoutNumber > 0 && `${people(r.withoutNumber)} left out: no terminal number, left or blocked`].filter(Boolean)
  return `${plural(r.jobs, 'job')} queued for ${people(r.people)}.${extra.length ? ` ${extra.join('. ')}.` : ''}`
}

export function unitTree(units: Choices['units'] | undefined): Choice<number>[] {
  const all = units ?? []
  const known = new Set(all.map((u) => u.id))
  const below = (parent: number | null, depth: number): Choice<number>[] =>
    all.filter((u) => (parent == null ? u.parentId == null || !known.has(u.parentId) : u.parentId === parent)).flatMap((u) => [{ value: u.id, label: u.name, hint: u.code, depth }, ...below(u.id, depth + 1)])
  return below(null, 0)
}
