import type { Screen } from '@/app/screens'

export const screens: Screen[] = [
  { area: 'reports', path: 'reports', title: 'Reports', menu: 10, needs: ['reports.view'], load: () => import('./Gallery.tsx'), words: 'report excel print pdf muster movement late absent overtime punch log headcount strength leave register joiners leavers summary payable days csv download' },
  { area: 'reports', path: 'reports/schedules', title: 'Sent regularly', menu: 20, needs: ['reports.schedule'], load: () => import('./Schedules.tsx'), words: 'schedule scheduled report automatic e-mail email daily weekly monthly send' },
  { area: 'reports', path: 'reports/payroll', title: 'Payroll export', menu: 30, needs: ['payroll.export'], load: () => import('./Payroll.tsx'), words: 'salary wages payroll payable days export layout month end hand over' },
  { area: 'reports', path: 'reports/:key', title: 'Report', needs: ['reports.view'], load: () => import('./Report.tsx') },
]
