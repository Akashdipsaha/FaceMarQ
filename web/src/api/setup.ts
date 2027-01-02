// Made from the C# records of the server by "npm run types". Do not edit.

export type NameFrom = 'EmployeeNumber' | 'Email'
export type SettingType = 'Text' | 'Number' | 'YesNo' | 'Choice' | 'Secret' | 'Emails'
export type UpdateStep = 'None' | 'Download' | 'Unpack' | 'Save' | 'Restart' | 'GoBack'
export type UserState = 'Active' | 'Disabled' | 'Expired' | 'Locked' | 'NeverSignedIn'

export interface ArchiveInput {
  archived: boolean
}

export interface AuditChange {
  field: string
  before: string | null
  after: string | null
}

export interface AuditChoices {
  kinds: AuditKind[]
  actions: string[]
  users: AuditUser[]
  signIns: boolean
}

export interface AuditKind {
  kind: string
  name: string
}

export interface AuditRow {
  id: number
  at: string
  userId: number | null
  userName: string
  address: string | null
  action: string
  kind: string
  what: string
  title: string
  changes: AuditChange[]
}

export interface AuditUser {
  id: number
  name: string
}

export interface ContactInput {
  name: string | null
  phone: string | null
  email: string | null
  secondEmail: string | null
}

export interface ContactRow {
  id: number
  name: string
  phone: string | null
  email: string | null
  secondEmail: string | null
  units: number
  terminals: number
}

export interface Counted {
  count: number
}

export interface ListInput {
  code: string | null
  name: string | null
  archived: boolean
}

export interface ListRow {
  id: number
  code: string
  name: string
  archived: boolean
  people: number
}

export interface ManyAccounts {
  unitIds: number[] | null
  departmentIds: number[] | null
  categoryIds: number[] | null
  roleId: number
  nameFrom: NameFrom
  ownUnit: boolean
  validUntil: string | null
}

export interface ManyMade {
  accounts: NewAccount[]
  left: number
  skipped: SkippedAccount[]
}

export interface ManyPreview {
  people: number
  ready: number
  atOnce: number
  skipped: SkippedAccount[]
}

export interface MoveEffect {
  gains: string[]
  loses: string[]
}

export interface NewAccount {
  id: number
  name: string
  displayName: string
  empNo: string | null
  password: string
}

export interface PermissionRow {
  key: string
  group: string
  label: string
  help: string
  held: boolean
}

export interface RecalculateAll {
  from: string
}

export interface RoleInput {
  name: string | null
  description: string | null
  permissions: string[] | null
}

export interface RoleRow {
  id: number
  name: string
  description: string | null
  isAdmin: boolean
  permissions: string[]
  users: number
  mayChange: boolean
  mayGive: boolean
}

export interface SettingRow {
  key: string
  group: string
  label: string
  help: string
  type: SettingType
  unit: string | null
  options: string[] | null
  value: unknown | null
  default: unknown | null
  changed: boolean
  changedAt: string | null
  least: number | null
  most: number | null
}

export interface SettingsInput {
  values: Record<string, unknown | null>
}

export interface SettingsSaved {
  changed: number
  daysChange: boolean
  needsRestart: boolean
}

export interface SignInRow {
  id: number
  name: string
  succeeded: boolean
  address: string | null
  at: string
}

export interface SkippedAccount {
  name: string
  empNo: string
  reason: string
}

export interface SystemState {
  version: string
  startedAt: string
  runtime: string
  machine: string
  databaseVersion: string
  databaseBytes: number
  tables: TableSize[]
  filesBytes: number
  files: number
  diskFree: number
  diskTotal: number
  dataFolder: string
  daysUntil: string | null
  today: string
  oldestSignIn: string | null
  openAlerts: number
  usersOnline: number
  mailReady: boolean
}

export interface SystemTask {
  id: number
  kind: string
  title: string
  state: string
  done: number
  total: number
  message: string | null
  startedBy: string | null
  startedAt: string
  finishedAt: string | null
}

export interface TableSize {
  name: string
  bytes: number
  rows: number
}

export interface TestMail {
  to: string | null
}

export interface UnitGrant {
  unitId: number
  withSubUnits: boolean
}

export interface UnitImport {
  lines: UnitImportLine[]
  saved: number
}

export interface UnitImportLine {
  line: number
  code: string
  name: string
  type: string | null
  parent: string | null
  contact: string | null
  known: boolean
  problem: string | null
}

export interface UnitInput {
  code: string | null
  name: string | null
  typeId: number
  parentId: number | null
  contactId: number | null
  address: string | null
  latitude: number | null
  longitude: number | null
  radiusMetres: number | null
  holidayGroupId: number | null
  recalculateFrom: string | null
}

export interface UnitMove {
  parentId: number | null
}

export interface UnitRow {
  id: number
  code: string
  name: string
  typeId: number
  type: string
  parentId: number | null
  contactId: number | null
  contact: string | null
  contactPhone: string | null
  address: string | null
  latitude: number | null
  longitude: number | null
  radiusMetres: number | null
  holidayGroupId: number | null
  holidayGroup: string | null
  archived: boolean
  people: number
  terminals: number
  shared: number
  hasOwnParent: boolean
}

export interface UnitTypeInput {
  name: string | null
  parentId: number | null
}

export interface UnitTypeRow {
  id: number
  name: string
  parentId: number | null
  units: number
}

export interface UpdateInput {
  version: string
}

export interface UpdateState {
  offered: boolean
  version: string
  latest: string | null
  news: string[]
  size: number
  checkedAt: string | null
  checkError: string | null
  step: UpdateStep
  percent: number
  error: string | null
  failed: string | null
  back: string | null
  left: string | null
}

export interface UserCounts {
  all: number
  active: number
  disabled: number
  expired: number
  locked: number
  neverSignedIn: number
}

export interface UserDetail {
  user: UserRow
  sessions: UserSession[]
  signIns: SignInRow[]
}

export interface UserInput {
  name: string | null
  displayName: string | null
  roleId: number
  employeeId: number | null
  units: UnitGrant[] | null
  disabled: boolean
  validUntil: string | null
}

export interface UserLink {
  id: number
  name: string
  empNo: string
  photoId: string | null
  left: boolean
}

export interface UserPage {
  rows: UserRow[]
  total: number
  counts: UserCounts
}

export interface UserRow {
  id: number
  name: string
  displayName: string
  roleId: number
  role: string
  isAdmin: boolean
  employee: UserLink | null
  units: UserUnitRow[]
  disabled: boolean
  validUntil: string | null
  state: UserState
  mustChangePassword: boolean
  lastSignIn: string | null
  sessions: number
  createdAt: string
  mayChange: boolean
}

export interface UserSession {
  ref: string
  since: string
  lastSeen: string
  address: string | null
  browser: string | null
  own: boolean
}

export interface UserUnitRow {
  unitId: number
  name: string
  withSubUnits: boolean
}
