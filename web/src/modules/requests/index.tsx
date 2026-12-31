import type { Screen } from '@/app/screens'

export const screens: Screen[] = [
  { area: 'time', path: 'time/requests', title: 'Requests', menu: 25, needs: ['requests.decide', 'time.view'], load: () => import('./Inbox.tsx'), words: 'approve leave approval inbox manual request attendance regularisation regularization missed punch late early exit outdoor duty on duty tour shift change pending waiting reject send back' },
  { area: 'time', path: 'time/leave', title: 'Leave', menu: 26, needs: ['requests.decide', 'time.view'], load: () => import('./Leave.tsx'), words: 'apply leave for employee leave balance opening balance carry forward encash encashment leave ledger who is away calendar grant credit import' },
  { area: 'setup', path: 'setup/leave', title: 'Leave setup', menu: 40, needs: ['leave.setup'], load: () => import('./LeaveSetup.tsx'), words: 'leave type master leave group leave year quota approver approval hierarchy reporting manager who decides levels casual sick earned' },
]
