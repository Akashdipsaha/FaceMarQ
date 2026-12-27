import type { Screen } from '@/app/screens'

export const screens: Screen[] = [
  { area: 'people', path: 'people', title: 'Directory', menu: 10, needs: ['people.view'], load: () => import('./Directory.tsx'), words: 'employee list employee master staff workers search transfer active inactive id change card retirement black list forbid block export all in excel forget employee photo additional informations' },
  { area: 'people', path: 'people/import', title: 'Import from Excel', menu: 20, needs: ['people.import'], load: () => import('./Import.tsx'), words: 'excel template to import excel template to update upload file bulk employee upload excel import mass change' },
  { area: 'people', path: 'people/changes', title: 'Joiners and leavers', menu: 30, needs: ['people.view'], load: () => import('./Changes.tsx'), words: 'birthday birthdays anniversary retirement retiring resigned left joined new employees transfers turnover attrition head count' },
  { area: 'people', path: 'people/add', title: 'Add a person', needs: ['people.edit'], load: () => import('./AddPerson.tsx') },
  { area: 'people', path: 'people/:id', title: 'Person', needs: ['people.view'], load: () => import('./Profile.tsx') },
]
