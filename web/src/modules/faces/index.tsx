import type { Screen } from '@/app/screens'

export const screens: Screen[] = [
  { area: 'people', path: 'people/faces', title: 'Faces', menu: 40, needs: ['faces.manage'], load: () => import('./Faces.tsx'), words: 'enrol enroll face registration template photo missing consent permission camera capture biometric' },
  { area: 'terminals', path: 'terminals/kiosks', title: 'Kiosks', menu: 50, needs: ['terminals.manage'], load: () => import('./Kiosks.tsx'), words: 'kiosk tablet phone pair pairing code web terminal browser camera' },
  { area: 'terminals', path: 'kiosk', title: 'FaceMarQ terminal', bare: true, load: () => import('./kiosk/Kiosk.tsx') },
]
