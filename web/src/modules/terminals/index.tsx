import type { Screen } from '@/app/screens'

export const screens: Screen[] = [
  { area: 'terminals', path: 'devices', title: 'Devices', menu: 10, needs: ['terminals.view'], load: () => import('./Terminals.tsx'), words: 'terminal device master device status offline online face machine kiosk clock serial number new device' },
  { area: 'terminals', path: 'devices/install', title: 'Install a device', needs: ['terminals.manage'], load: () => import('./Install.tsx'), words: 'add device new device master server address port setup' },
  { area: 'terminals', path: 'devices/jobs', title: 'Jobs', menu: 20, needs: ['terminals.view'], load: () => import('./Jobs.tsx'), words: 'memory dump download records command status retry cancel pending failed get template enroll remove manager' },
  { area: 'terminals', path: 'devices/send', title: 'Send people', menu: 30, needs: ['terminals.send'], load: () => import('./Send.tsx'), words: 'employee device upload user face validation data validation transfer template missing face delete user from device' },
  { area: 'terminals', path: 'devices/sharing', title: 'Sharing groups', menu: 40, needs: ['terminals.view'], load: () => import('./Sharing.tsx'), words: 'ou device auto download ou group units share faces' },
  { area: 'terminals', path: 'devices/:id', title: 'Device', needs: ['terminals.view'], load: () => import('./Terminal.tsx') },
]
