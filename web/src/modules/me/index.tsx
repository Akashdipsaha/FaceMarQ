import type { Screen } from '@/app/screens'

export const screens: Screen[] = [
  { area: 'me', path: 'me', title: 'My attendance', menu: 10, own: true, load: () => import('./MyAttendance.tsx'), words: 'my attendance my punches in out time today hours worked self service employee calendar' },
  { area: 'me', path: 'me/requests', title: 'My requests', menu: 20, own: true, load: () => import('./MyRequests.tsx'), words: 'apply leave my leave leave balance leave status tour outdoor duty manual request attendance regularisation regularization missed punch forgot punch shift change withdraw cancel leave' },
  { area: 'me', path: 'me/punch', title: 'Punch', menu: 30, own: true, load: () => import('./Punch.tsx'), words: 'mobile punch phone punch selfie punch location gps mark attendance check in check out' },
  { area: 'me', path: 'me/profile', title: 'My data', menu: 40, load: () => import('./MyData.tsx'), words: 'my profile change password privacy consent signed in devices sessions download my data' },
  { area: 'me', path: 'me/decide', title: 'Requests to decide', load: () => import('../requests/Inbox.tsx') },
]
