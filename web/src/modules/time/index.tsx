import type { Screen } from '@/app/screens'

export const screens: Screen[] = [
  { area: 'time', path: 'time', title: 'Daily register', menu: 10, needs: ['time.view'], load: () => import('./Register.tsx'), words: 'daily attendance report manual attendance late early exit list present absent punch correction four punch in out attendance dashboard' },
  { area: 'time', path: 'time/muster', title: 'Muster', menu: 20, needs: ['time.view'], load: () => import('./Muster.tsx'), words: 'periodic muster monthly attendance register master sheet summary present days month grid' },
  { area: 'time', path: 'time/exceptions', title: 'Exceptions', menu: 30, needs: ['time.view'], load: () => import('./Exceptions.tsx'), words: 'exceptional punch resolve access denied unknown number not recognised single punch phone mobile approval continuous absent' },
  { area: 'time', path: 'time/roster', title: 'Roster', menu: 40, needs: ['time.view'], load: () => import('./Roster.tsx'), words: 'shift roster roaster shift allocation week off plan rotate template duty import' },
  { area: 'time', path: 'time/shifts', title: 'Shifts', menu: 50, needs: ['time.setup'], load: () => import('./Shifts.tsx'), words: 'shift master auto shift scheme selected shift non shift group grace night late after early exit before overtime slab entry threshold' },
  { area: 'time', path: 'time/holidays', title: 'Holidays', menu: 60, needs: ['time.setup'], load: () => import('./Holidays.tsx'), words: 'holiday master holiday group ou holiday ou setting calendar festival assignment' },
  { area: 'time', path: 'time/closing', title: 'Closing months', menu: 70, needs: ['time.lock', 'time.setup'], load: () => import('./Closing.tsx'), words: 'lock month payroll close reopen compute attendance recalculate process attendance reprocess' },
  { area: 'time', path: 'time/person/:id', title: 'Attendance of one person', needs: ['time.view'], load: () => import('./PersonMonth.tsx') },
]
