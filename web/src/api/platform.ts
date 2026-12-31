// Made from the C# records of the server by "npm run types". Do not edit.

export type Severity = 'Info' | 'Warning' | 'Serious'

export interface AlertRow {
  id: number
  severity: Severity
  title: string
  text: string | null
  link: string | null
  raisedAt: string
  resolvedAt: string | null
  seen: boolean
}

export interface Choice {
  id: number
  name: string
  code: string | null
}

export interface Choices {
  units: UnitChoice[]
  departments: Choice[]
  designations: Choice[]
  grades: Choice[]
  batches: Choice[]
  categories: Choice[]
  shifts: ShiftChoice[]
  autoGroups: Choice[]
  holidayGroups: Choice[]
  leaveTypes: Choice[]
}

export interface DayTotals {
  worked: number
  single: number
  absent: number
  weeklyOff: number
  holiday: number
  leave: number
  duty: number
  late: number
  early: number
  workMinutes: number
  overtimeMinutes: number
  paid: number
}

export interface PasswordInput {
  current: string | null
  new: string
}

export interface PersonChoice {
  id: number
  name: string
  empNo: string
  unit: string
  photoId: string | null
}

export interface SetupInput {
  company: string
  displayName: string
  name: string
  password: string
  code: string | null
}

export interface ShiftChoice {
  id: number
  code: string
  name: string
  startsAt: number
  endsAt: number
  timed: boolean
}

export interface SignInInput {
  name: string | null
  password: string | null
}

export interface SignInState {
  company: string
  zone: string
  needsSetup: boolean
  needsCode: boolean
  me: SignedIn | null
}

export interface SignedIn {
  userId: number
  name: string
  displayName: string
  role: string
  isAdmin: boolean
  mustChangePassword: boolean
  employeeId: number | null
  photoId: string | null
  permissions: string[]
  hasUnits: boolean
}

export interface TaskInfo {
  id: number
  kind: string
  title: string
  state: string
  done: number
  total: number
  message: string | null
  startedAt: string
  finishedAt: string | null
}

export interface UnitChoice {
  id: number
  name: string
  code: string
  parentId: number | null
  type: string
}
