import type { ComponentType } from 'react'
import type { IconName } from '@/ui'

export type Area = 'today' | 'people' | 'time' | 'terminals' | 'reports' | 'setup' | 'me'

/** One page. Each module lists its own in web/src/modules/<module>/index.tsx, and the app finds them there. */
export type Screen = {
  area: Area
  /** Without the leading slash. May hold parameters: people/:id */
  path: string
  title: string
  load: () => Promise<{ default: ComponentType }>
  /** Any one of these permissions. Empty: everybody. */
  needs?: string[]
  /** Only for accounts that are linked to an employee. */
  own?: boolean
  /** Place in the side menu. Leave out for pages reached from others. */
  menu?: number
  /** What people may type in the search box, including names common in other systems. */
  words?: string
  /** Fills the whole window without the menu, such as the punch terminal. */
  bare?: boolean
}

export const areas: Record<Area, { title: string; icon: IconName; short?: string }> = {
  today: { title: 'Today', icon: 'house' },
  people: { title: 'People', icon: 'users-three' },
  time: { title: 'Time', icon: 'clock' },
  terminals: { title: 'Device Manager', short: 'Devices', icon: 'device-tablet' },
  reports: { title: 'Reports', icon: 'chart-bar' },
  setup: { title: 'Setup', icon: 'gear' },
  me: { title: 'My attendance', icon: 'user' },
}

const found = import.meta.glob<{ screens: Screen[] }>('../modules/*/index.tsx', { eager: true })
export const screens: Screen[] = Object.values(found).flatMap((m) => m.screens)
/** The pages somebody may open. */
export const screensFor = (me: { employeeId: number | null; can: (...any: string[]) => boolean }) => screens.filter((s) => me.can(...(s.needs ?? [])) && (!s.own || me.employeeId != null))
export const menuOf = (area: Area) => screens.filter((s) => s.area === area && s.menu != null).sort((a, b) => a.menu! - b.menu!)
