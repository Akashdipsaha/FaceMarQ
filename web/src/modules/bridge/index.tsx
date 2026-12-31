import type { Screen } from '@/app/screens'

export const screens: Screen[] = [
  { area: 'setup', path: 'setup/import', title: 'Import old records', menu: 90, needs: ['setup.system'], load: () => import('./Import.tsx'), words: 'migration switch over sql server database old system copy follow history transfer' },
]
