import type { Screen } from '@/app/screens'

export const screens: Screen[] = [
  { area: 'setup', path: 'setup/smartface', title: 'SmartFace import', menu: 90, needs: ['setup.system'], load: () => import('./SmartFace.tsx'), words: 'migration switch over sql server database old system copy follow history transfer' },
]
