import { getZone, showDay, today } from '@/lib/dates'

/** Clock time of a local date and time such as 2026-01-31T08:05:00. */
export const clockTime = (local: string) => local.slice(11, 16)

/** A moment in the company's time zone: "today at 08:05" or "31 Jan at 08:05". */
export function moment(at: string): string {
  const d = new Date(at)
  const day = new Intl.DateTimeFormat('en-CA', { timeZone: getZone() }).format(d)
  const time = new Intl.DateTimeFormat('en-GB', { timeZone: getZone(), hour: '2-digit', minute: '2-digit', hourCycle: 'h23' }).format(d)
  return `${day === today() ? 'today' : showDay(day, 'short')} at ${time}`
}

/** 4268504 minutes as 71,142 hours. */
export const hours = (minutes: number) => new Intl.NumberFormat('en-IN').format(Math.round(minutes / 60))
