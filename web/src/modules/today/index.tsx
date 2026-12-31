import type { Screen } from '@/app/screens'

export const screens: Screen[] = [
  { area: 'today', path: 'today', title: 'Overview', menu: 10, needs: ['today.view'], load: () => import('./Overview.tsx'), words: 'dashboard home present absent late summary headcount attendance rate not punched birthday' },
  { area: 'today', path: 'today/live', title: 'Live punches', menu: 20, needs: ['today.view'], load: () => import('./Live.tsx'), words: 'monitor real time gate screen wall log transactions' },
  { area: 'today', path: 'today/inside', title: 'Who is inside', menu: 30, needs: ['today.view'], load: () => import('./Inside.tsx'), words: 'emergency evacuation fire roll call headcount occupancy muster point' },
]
