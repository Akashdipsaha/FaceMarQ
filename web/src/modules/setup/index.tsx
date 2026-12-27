import type { Screen } from '@/app/screens'

export const screens: Screen[] = [
  { area: 'setup', path: 'setup/lists', title: 'Lists', menu: 20, needs: ['setup.lists'], load: () => import('./Lists.tsx'), words: 'department designation grade batch category master' },
]
