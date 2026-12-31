import type { Screen } from '@/app/screens'

export const screens: Screen[] = [
  { area: 'setup', path: 'setup/units', title: 'Units', menu: 10, needs: ['setup.units'], load: () => import('./Units.tsx'), words: 'ou organisation organization structure branch mill plant site location company contact owner geofence place radius' },
  { area: 'setup', path: 'setup/lists', title: 'Lists', menu: 20, needs: ['setup.lists'], load: () => import('./Lists.tsx'), words: 'department designation grade batch category master' },
  { area: 'setup', path: 'setup/users', title: 'Users', menu: 30, needs: ['setup.users'], load: () => import('./Users.tsx'), words: 'account login sign-in password reset session operator self service' },
  { area: 'setup', path: 'setup/roles', title: 'Roles', menu: 35, needs: ['setup.users'], load: () => import('./Roles.tsx'), words: 'user role permission rights access privilege authority' },
  { area: 'setup', path: 'setup/settings', title: 'Settings', menu: 60, needs: ['setup.system'], load: () => import('./Settings.tsx'), words: 'configuration parameter sql server database connection overtime half day mail smtp e-mail security options' },
  { area: 'setup', path: 'setup/audit', title: 'Audit trail', menu: 70, needs: ['audit.view'], load: () => import('./Audit.tsx'), words: 'log history changes who changed activity trail sign-in log' },
  { area: 'setup', path: 'setup/system', title: 'System', menu: 80, needs: ['setup.system'], load: () => import('./System.tsx'), words: 'version server database backup disk task status about health' },
]
