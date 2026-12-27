/*
  A calendar day is always the text "2026-12-27" and a month "2026-12". Days are never held as
  a Date, because that would shift them when a browser sits in another time zone.
*/
export type Day = string
export type Month = string

const DAY = 86_400_000
const ms = (d: Day) => Date.parse(`${d}T00:00:00Z`)
const day = (n: number): Day => new Date(n).toISOString().slice(0, 10)

/** The company's time zone. The server sends it at sign-in. */
let zone = 'Asia/Kolkata'
export const setZone = (z: string) => void (zone = z)
export const getZone = () => zone

export const today = (): Day => new Intl.DateTimeFormat('en-CA', { timeZone: zone }).format(new Date())
/** Minutes after midnight, now, at the company. */
export const nowMinutes = (at: Date | string = new Date()): number => {
  const p = new Intl.DateTimeFormat('en-GB', { timeZone: zone, hour: '2-digit', minute: '2-digit', hourCycle: 'h23' }).format(typeof at === 'string' ? new Date(at) : at)
  return Number(p.slice(0, 2)) * 60 + Number(p.slice(3, 5))
}
export const addDays = (d: Day, n: number): Day => day(ms(d) + n * DAY)
export const daysBetween = (a: Day, b: Day): number => Math.round((ms(b) - ms(a)) / DAY)
/** 0 is Sunday. */
export const weekday = (d: Day): number => new Date(ms(d)).getUTCDay()
export const monthOf = (d: Day): Month => d.slice(0, 7)
export const firstOf = (m: Month): Day => `${m}-01`
export const lastOf = (m: Month): Day => addDays(firstOf(addMonths(m, 1)), -1)
export const addMonths = (m: Month, n: number): Month => {
  const [y, mo] = m.split('-').map(Number) as [number, number]
  const t = y * 12 + (mo - 1) + n
  return `${String(Math.floor(t / 12)).padStart(4, '0')}-${String((((t % 12) + 12) % 12) + 1).padStart(2, '0')}`
}
export const eachDay = (from: Day, to: Day): Day[] => Array.from({ length: Math.max(0, daysBetween(from, to) + 1) }, (_, i) => addDays(from, i))
/** Monday of the week the day falls in. */
export const weekStart = (d: Day): Day => addDays(d, -((weekday(d) + 6) % 7))

const fmt = (o: Intl.DateTimeFormatOptions) => new Intl.DateTimeFormat('en-GB', { ...o, timeZone: 'UTC' })
const F = {
  short: fmt({ day: 'numeric', month: 'short' }),
  normal: fmt({ day: 'numeric', month: 'short', year: 'numeric' }),
  full: fmt({ weekday: 'short', day: 'numeric', month: 'short', year: 'numeric' }),
  long: fmt({ weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' }),
  month: fmt({ month: 'long', year: 'numeric' }),
  weekday: fmt({ weekday: 'short' }),
}
/** "27 Dec 2026" and its shorter and longer forms. */
export const showDay = (d: Day | null | undefined, style: keyof typeof F = 'normal'): string => (d ? F[style].format(ms(d.slice(0, 10))).replace(',', '') : '–')
export const showMonth = (m: Month): string => F.month.format(ms(firstOf(m)))
export const showRange = (from: Day, to: Day): string =>
  from === to ? showDay(from) : monthOf(from) === monthOf(to) ? `${Number(from.slice(8))} to ${showDay(to)}` : from.slice(0, 4) === to.slice(0, 4) ? `${showDay(from, 'short')} to ${showDay(to)}` : `${showDay(from)} to ${showDay(to)}`

const MONTHS = ['jan', 'feb', 'mar', 'apr', 'may', 'jun', 'jul', 'aug', 'sep', 'oct', 'nov', 'dec']
/** Reads what people type: 27/12/2026, 27-12-26, 27 dec, 271226, 2026-12-27. */
export function parseDay(text: string): Day | null {
  const t = text.trim().toLowerCase()
  if (!t) return null
  const thisYear = Number(today().slice(0, 4))
  let y: number, m: number, d: number
  let hit: RegExpExecArray | null
  if ((hit = /^(\d{4})-(\d{1,2})-(\d{1,2})$/.exec(t))) [y, m, d] = [Number(hit[1]), Number(hit[2]), Number(hit[3])]
  else if ((hit = /^(\d{1,2})[\s/.-]+([a-z]{3})[a-z]*(?:[\s/.,-]+(\d{2,4}))?$/.exec(t))) [d, m, y] = [Number(hit[1]), MONTHS.indexOf(hit[2]!) + 1, hit[3] ? Number(hit[3]) : thisYear]
  else if ((hit = /^(\d{1,2})[\s/.-](\d{1,2})(?:[\s/.-](\d{2,4}))?$/.exec(t))) [d, m, y] = [Number(hit[1]), Number(hit[2]), hit[3] ? Number(hit[3]) : thisYear]
  else if ((hit = /^(\d{2})(\d{2})(\d{2}|\d{4})$/.exec(t))) [d, m, y] = [Number(hit[1]), Number(hit[2]), Number(hit[3])]
  else return null
  if (y < 100) y += y > 60 ? 1900 : 2000
  if (m < 1 || m > 12 || d < 1) return null
  const out = `${y}-${String(m).padStart(2, '0')}-${String(d).padStart(2, '0')}`
  return Number.isNaN(ms(out)) || day(ms(out)) !== out ? null : out
}
