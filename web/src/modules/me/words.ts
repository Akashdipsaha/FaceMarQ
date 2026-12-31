import type { MyDay, PunchSource } from '@/api/requests'
import { type Day, daysBetween, nowMinutes, showDay, today } from '@/lib/dates'
import { hhmm, type Span, type Tick, type Tone } from '@/ui'
import { isNight, minutesOf, span, time } from '../requests/words'

const SYMBOLS: Record<string, { name: string; tone: Tone }> = {
  P: { name: 'Present', tone: 'ok' },
  Lt: { name: 'Came late', tone: 'late' },
  EE: { name: 'Left early', tone: 'late' },
  LE: { name: 'Late and left early', tone: 'late' },
  PX: { name: 'A punch is missing', tone: 'miss' },
  HD: { name: 'Half day', tone: 'half' },
  A: { name: 'Absent', tone: 'absent' },
  WO: { name: 'Weekly off', tone: 'away' },
  WOP: { name: 'Worked on a day off', tone: 'ok' },
  HO: { name: 'Holiday', tone: 'holiday' },
  HOP: { name: 'Worked on a holiday', tone: 'ok' },
  OD: { name: 'On duty elsewhere', tone: 'holiday' },
}

/** One day in words, as the person would say it. */
export function dayWords(d: MyDay): { text: string; tone: Tone; symbol: string } {
  const now = today()
  if (d.atWork) return { text: 'At work', tone: 'ok', symbol: 'In' }
  if (!d.employed) return { text: 'Not employed here', tone: 'away', symbol: '' }
  if (d.date === now && (d.symbol === 'A' || !d.symbol) && !d.punches.length) return { text: 'Not in yet', tone: 'away', symbol: '' }
  if (!d.symbol) return { text: d.shift ? `Shift ${d.shift}` : 'Working day', tone: 'away', symbol: '' }
  const s = SYMBOLS[d.symbol]
  if (d.excused && (d.symbol === 'Lt' || d.symbol === 'EE' || d.symbol === 'LE')) return { text: 'Present, excused', tone: 'ok', symbol: d.symbol }
  if (s) return { text: d.symbol === 'HO' && d.holiday ? d.holiday : s.name, tone: s.tone, symbol: d.symbol }
  return { text: d.leave ? (d.symbol.includes('-') ? `Worked, and half a day of ${d.leave.toLowerCase()}` : d.leave) : 'On leave', tone: 'leave', symbol: d.symbol }
}

export const SOURCES: Record<PunchSource, string> = { Terminal: 'Terminal', Kiosk: 'Kiosk', Phone: 'Phone', Manual: 'Added by hand', Import: 'From a file' }

/** What somebody wants to know first: am I in, and since when. */
export function headline(d: MyDay): string {
  const at = d.punches.filter((p) => !p.waiting)
  if (d.atWork && at.length) return `At work since ${time(at.at(-1)!.at)}`
  if (at.length > 1) return `Left at ${time(at.at(-1)!.at)}`
  if (at.length) return `Punched at ${time(at[0]!.at)}`
  if (d.punches.length) return 'Your punch waits for approval'
  if (d.holiday) return d.holiday
  if (d.leave) return 'You are on leave'
  if (d.onDuty) return 'On duty elsewhere'
  if (d.isRest) return 'Today is your day off'
  return 'Not in yet'
}

/** The day as a line: shift, time at work and punches. */
export function lineOf(d: MyDay) {
  const night = isNight(d.shiftStart, d.shiftEnd)
  const end = d.shiftEnd == null ? null : d.shiftEnd + (night ? 1440 : 0)
  const shift = d.timed && d.shiftStart != null && end != null ? { from: d.shiftStart, to: end, label: `Shift ${d.shift}` } : null
  const at = d.punches.filter((p) => !p.waiting).map((p) => minutesOf(d.date, p.at))
  const now = daysBetween(d.date, today()) * 1440 + nowMinutes()
  const open = d.atWork && at.length ? [...at, now] : at
  const spans: Span[] = []
  for (let i = 0; i + 1 < open.length; i++) spans.push({ from: open[i]!, to: open[i + 1]!, kind: i % 2 ? 'break' : 'work' })
  if (d.late && at.length) spans.push({ from: at[0]! - d.late, to: at[0]!, kind: 'late' })
  if (d.early && at.length > 1) spans.push({ from: at.at(-1)!, to: at.at(-1)! + d.early, kind: 'early' })
  const punches: Tick[] = at.map((m, i) => ({ at: m, dir: i % 2 ? 'out' : 'in', manual: d.punches[i]?.source === 'Manual' }))
  const marks = [...at, ...(shift ? [shift.from, shift.to] : []), ...(d.atWork ? [now] : [])]
  let [from, to] = marks.length ? [Math.floor((Math.min(...marks) - 20) / 60) * 60, Math.ceil((Math.max(...marks) + 20) / 60) * 60] : [360, 1320]
  // at least twelve hours, so that the hours under the line have room on a phone
  for (let side = 0; to - from < 720; side++) side % 2 ? (from -= 60) : (to += 60)
  return { from, to, shift, spans, punches, now: d.date === today() || d.atWork ? now : null }
}

export const shiftOf = (d: MyDay) => (d.shift ? `Shift ${d.shift}${d.timed && d.shiftStart != null && d.shiftEnd != null ? `, ${hhmm(d.shiftStart)} to ${hhmm(d.shiftEnd)}` : ''}` : d.isRest ? 'Weekly off' : d.holiday ? 'Holiday' : 'No fixed shift')
export const facts = (d: MyDay) => [d.late && !d.excused && `${span(d.late)} late`, d.early && !d.excused && `left ${span(d.early)} early`].filter(Boolean).join(', ')
export const dayName = (d: Day) => (d === today() ? 'Today' : showDay(d, 'full'))
