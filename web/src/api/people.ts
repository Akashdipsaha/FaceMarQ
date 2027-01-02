// Made from the C# records of the server by "npm run types". Do not edit.

export type DayCode = 'Absent' | 'Present' | 'OnePunch' | 'HalfDay' | 'OnDuty'
export type Direction = 'None' | 'In' | 'Out'
export type DocumentKind = 'PoliceCheck' | 'Medical' | 'Training' | 'GatePass' | 'Contract' | 'Licence' | 'Other'
export type EmployeeState = 'Active' | 'Left'
export type Gender = 'Male' | 'Female' | 'Other'
export type HoursMode = 'FirstInToLastOut' | 'EveryPair' | 'FirstToLastPunch'
export type LeavingReason = 'Retired' | 'Resigned' | 'Death' | 'VoluntaryRetirement' | 'ContractEnded' | 'Inactive' | 'ValidityOver'
export type OnTerminal = 'Wanted' | 'Present' | 'Removing' | 'Failed'
export type PunchSource = 'Terminal' | 'Kiosk' | 'Phone' | 'Manual' | 'Import'
export type PunchState = 'Counted' | 'Waiting' | 'Refused' | 'Removed'
export type ShiftMode = 'Fixed' | 'Flexible' | 'Auto'
export type VerifiedBy = 'Unknown' | 'Face' | 'Card' | 'Finger' | 'Pin'

export interface BlockInput {
  ids: number[]
  from: string | null
  until: string | null
  reason: string | null
}

export interface BulkRuleInput {
  ids: number[]
  rule: RuleInput
  keepRest: boolean
}

export interface ChangeRow {
  personId: number
  empNo: string
  name: string
  photoId: string | null
  unit: string
  department: string | null
  designation: string | null
  date: string
  detail: string | null
  note: string | null
}

export interface ChangesSummary {
  joined: number
  left: number
  moved: number
  birthdays: number
  anniversaries: number
  retiring: number
  active: number
  months: MonthTurn[]
}

export interface DocumentInput {
  kind: DocumentKind
  number: string | null
  validFrom: string | null
  validUntil: string | null
  note: string | null
}

export interface DocumentRow {
  id: number
  kind: DocumentKind
  number: string | null
  validFrom: string | null
  validUntil: string
  note: string | null
  replaced: boolean
}

export interface Duplicate {
  field: string
  message: string
  stops: boolean
  personId: number | null
}

export interface DuplicateInput {
  id: number | null
  empNo: string | null
  deviceNo: number | null
  cardNo: string | null
  phone: string | null
  aadhaar: string | null
  name: string | null
  birthDate: string | null
}

export interface GroupInput {
  ids: number[]
  set: string[]
  departmentId: number | null
  designationId: number | null
  gradeId: number | null
  batchId: number | null
  categoryId: number | null
  mayPunchByPhone: boolean | null
}

export interface HistoryRow {
  id: number
  at: string
  by: string
  action: string
  what: string
  values: string[][]
}

export interface IdsInput {
  ids: number[]
}

export interface ImportCheck {
  columns: ImportColumn[]
  rows: number
  adds: number
  updates: number
  same: number
  wrong: number
  newValues: ImportNew[]
  preview: ImportRow[]
}

export interface ImportColumn {
  heading: string
  field: string | null
  sample: string | null
}

export interface ImportField {
  key: string
  label: string
  group: string
  help: string
  needed: boolean
}

export interface ImportNew {
  field: string
  name: string
  people: number
  allowed: boolean
}

export interface ImportOptions {
  mode: string
  columns: Record<string, string | null> | null
  defaultRule: string
  create: string[]
  skipWrong: boolean
  sendToTerminals: boolean
}

export interface ImportRow {
  row: number
  action: string
  empNo: string | null
  name: string | null
  cells: Record<string, string>
  errors: Record<string, string>
  changes: string[]
}

export interface LeaveEffect {
  terminals: number
  accounts: number
  requests: number
  roster: number
  punchesAfter: number
}

export interface LeaveInput {
  ids: number[]
  lastDay: string | null
  reason: LeavingReason | null
  note: string | null
}

export interface LeavingRow {
  leftOn: string
  reason: LeavingReason
  note: string | null
  returnedOn: string | null
}

export interface MonthTurn {
  month: string
  joined: number
  left: number
}

export interface MoveEffect {
  moving: number
  joins: string[]
  stays: string[]
  leaves: string[]
  calendarChanges: boolean
}

export interface MoveInput {
  ids: number[]
  unitId: number | null
  since: string | null
  note: string | null
}

export interface NewPersonInput {
  person: PersonInput
  unitId: number | null
  rule: RuleInput
  private: PrivateInput | null
  sendToTerminals: boolean
}

export interface NumberSuggestion {
  empNo: string
  deviceNo: number
  terminals: number
}

export interface PeopleChanged {
  people: number
  skipped: number
  taskId: number | null
}

export interface PeopleSummary {
  active: number
  noFace: number
  neverPunched: number
  notSeen: number
  notSeenDays: number
  documents: number
  documentDays: number
  blocked: number
  joined: number
  left: number
}

export interface PersonDay {
  date: string
  symbol: string
  code: DayCode
  isRest: boolean
  isHoliday: boolean
  leave: string | null
  leaveDays: number
  shift: string | null
  firstIn: string | null
  lastOut: string | null
  lateMinutes: number
  earlyMinutes: number
  excused: boolean
  workMinutes: number | null
  overtimeMinutes: number
  corrected: boolean
  atWork: boolean
}

export interface PersonDetail {
  row: PersonRow
  departmentId: number | null
  designationId: number | null
  gradeId: number | null
  batchId: number | null
  categoryId: number | null
  hasPin: boolean
  blockReason: string | null
  leftNote: string | null
  userName: string | null
  documents: number
  terminals: number
  filled: string[] | null
  createdAt: string
}

export interface PersonInput {
  empNo: string | null
  deviceNo: number | null
  cardNo: string | null
  name: string | null
  gender: Gender | null
  birthDate: string | null
  joinDate: string | null
  email: string | null
  phone: string | null
  departmentId: number | null
  designationId: number | null
  gradeId: number | null
  batchId: number | null
  categoryId: number | null
  mayPunchByPhone: boolean
}

export interface PersonMonth {
  days: PersonDay[]
  totals: DayTotals
  lateMinutes: number
  lastPunches: PersonPunch[]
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

export interface PersonPunch {
  at: string
  direction: Direction
  terminal: string | null
  source: PunchSource
  verified: VerifiedBy
  state: PunchState
}

export interface PersonRow {
  id: number
  empNo: string
  deviceNo: number | null
  cardNo: string | null
  name: string
  photoId: string | null
  unitId: number
  unit: string
  department: string | null
  designation: string | null
  grade: string | null
  batch: string | null
  category: string | null
  gender: Gender | null
  birthDate: string | null
  joinDate: string | null
  phone: string | null
  email: string | null
  mayPunchByPhone: boolean
  state: EmployeeState
  leftOn: string | null
  leftReason: LeavingReason | null
  blockedFrom: string | null
  blockedUntil: string | null
  hasFace: boolean
  lastPunch: string | null
  rule: PersonRule | null
  movesOn: string | null
  movesTo: string | null
  nextDocument: DocumentKind | null
  nextDocumentUntil: string | null
}

export interface PersonRule {
  since: string
  mode: ShiftMode
  shiftId: number | null
  shiftCode: string | null
  shiftName: string | null
  startsAt: number | null
  endsAt: number | null
  autoGroupId: number | null
  autoGroup: string | null
  rest: string
  holidayGroupId: number | null
  holidayGroup: string | null
  hours: HoursMode
  lateApplies: boolean
  overtimeApplies: boolean
  onePunchIsEnough: boolean
  earlyArrivalCounts: boolean
}

export interface PersonTerminal {
  terminalId: number
  terminal: string
  unit: string
  state: OnTerminal
  hasFace: boolean
  reachable: boolean
  updatedAt: string
  waiting: string | null
  kiosk: boolean
}

export interface PersonUnitRow {
  since: string
  unitId: number
  unit: string
  note: string | null
  createdAt: string
  by: string | null
}

export interface PersonUnits {
  units: PersonUnitRow[]
  leavings: LeavingRow[]
}

export interface PinInput {
  pin: string | null
}

export interface PrivateDetails {
  fatherName: string | null
  address: string | null
  emergencyContact: string | null
  pfNo: string | null
  esiNo: string | null
  uan: string | null
  panNo: string | null
  aadhaarLast4: string | null
  maritalStatus: string | null
  bloodGroup: string | null
}

export interface PrivateInput {
  fatherName: string | null
  address: string | null
  emergencyContact: string | null
  pfNo: string | null
  esiNo: string | null
  uan: string | null
  panNo: string | null
  aadhaar: string | null
  maritalStatus: string | null
  bloodGroup: string | null
}

export interface ReturnInput {
  ids: number[]
  on: string | null
}

export interface RuleInput {
  since: string | null
  mode: ShiftMode
  shiftId: number | null
  autoGroupId: number | null
  rest: string | null
  holidayGroupId: number | null
  hours: HoursMode
  lateApplies: boolean
  overtimeApplies: boolean
  onePunchIsEnough: boolean
  earlyArrivalCounts: boolean
  replaces: string | null
}

export interface TaskStarted {
  taskId: number
}
