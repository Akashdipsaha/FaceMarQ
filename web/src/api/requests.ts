// Made from the C# records of the server by "npm run types". Do not edit.

export type Decision = 'Approve' | 'Reject' | 'SendBack' | 'Revoke' | 'Keep'
export type Direction = 'None' | 'In' | 'Out'
export type InboxView = 'Mine' | 'Open' | 'Decided'
export type PunchSource = 'Terminal' | 'Kiosk' | 'Phone' | 'Manual' | 'Import'
export type RequestKind = 'Leave' | 'MissedPunch' | 'LateOrEarly' | 'Duty' | 'ShiftChange'
export type RequestState = 'Waiting' | 'SentBack' | 'Approved' | 'Rejected' | 'Withdrawn' | 'Revoked'

export interface AwayBar {
  requestId: number
  kind: RequestKind
  firstDay: string
  lastDay: string
  halfDay: boolean
  code: string
  what: string
  waiting: boolean
}

export interface AwayHoliday {
  date: string
  name: string
}

export interface AwayLine {
  employeeId: number
  name: string
  empNo: string
  photoId: string | null
  unit: string
  department: string | null
  bars: AwayBar[]
}

export interface AwayMonth {
  month: string
  rows: AwayLine[]
  total: number
  counts: number[]
  holidays: AwayHoliday[]
}

export interface AwayPerson {
  name: string
  firstDay: string
  lastDay: string
  what: string
  waiting: boolean
}

export interface BalanceImport {
  rows: BalanceImportRow[]
  good: number
  bad: number
  unchanged: number
  saved: boolean
}

export interface BalanceImportRow {
  line: number
  empNo: string
  name: string | null
  values: BalanceImportValue[]
  problem: string | null
}

export interface BalanceImportValue {
  code: string
  before: number | null
  after: number
}

export interface BalancePage {
  year: number
  years: LeaveYearChoice[]
  types: LeaveTypeHead[]
  rows: BalanceRow[]
  total: number
}

export interface BalanceRow {
  employeeId: number
  name: string
  empNo: string
  photoId: string | null
  unit: string
  department: string | null
  figures: LeaveFigure[]
}

export interface CarryInput {
  fromYear: number
  leaveTypeId: number | null
  atMost: number | null
  unitIds: number[] | null
  preview: boolean
}

export interface CarryResult {
  people: number
  days: number
  capped: number
  already: number
}

export interface DecideRequests {
  ids: number[]
  decision: Decision
  note: string | null
}

export interface DeciderLevel {
  level: number
  users: DeciderUser[]
}

export interface DeciderRule {
  employeeId: number | null
  departmentId: number | null
  unitId: number | null
  scope: string
  detail: string | null
  people: number
  levels: DeciderLevel[]
}

export interface DeciderRuleInput {
  employeeId: number | null
  departmentId: number | null
  unitId: number | null
  levels: number[][]
  isNew: boolean
}

export interface DeciderScope {
  employeeId: number | null
  departmentId: number | null
  unitId: number | null
}

export interface DeciderTest {
  name: string
  unit: string
  department: string | null
  rule: DeciderRule | null
  overruled: string[]
  alsoMay: string[]
  skipsSelf: boolean
}

export interface DeciderUser {
  id: number
  name: string
  role: string
  empNo: string | null
  canSignIn: boolean
}

export interface DecisionProblem {
  id: number
  name: string
  problem: string
}

export interface DecisionResult {
  done: number
  passedOn: number
  problems: DecisionProblem[]
}

export interface EndSessions {
  id: string | null
}

export interface GrantInput {
  employeeIds: number[]
  leaveTypeId: number | null
  year: number
  days: number | null
  note: string | null
}

export interface GrantRow {
  id: number
  typeId: number
  code: string
  days: number
  note: string | null
}

export interface InboxPage {
  rows: RequestRow[]
  total: number
  mine: number
  open: number
  kinds: KindCount[]
}

export interface KindCount {
  kind: RequestKind
  count: number
}

export interface LeaveFigure {
  typeId: number
  given: number | null
  taken: number
  waiting: number
  left: number | null
}

export interface LeaveLedger {
  employeeId: number
  name: string
  empNo: string
  photoId: string | null
  unit: string
  year: number
  yearName: string
  types: LeaveTypeHead[]
  figures: LeaveFigure[]
  yearly: YearlyRow[]
  grants: GrantRow[]
  taken: TakenRow[]
}

export interface LeaveRules {
  countDaysOff: boolean
  overdraw: boolean
  partYear: boolean
  yearStarts: number
}

export interface LeaveTypeHead {
  id: number
  code: string
  name: string
  kept: boolean
}

export interface LeaveTypeInput {
  code: string | null
  name: string | null
  paid: boolean
  daysPerYear: number | null
  archived: boolean
  paidFrom: string | null
}

export interface LeaveTypeRow {
  id: number
  code: string
  name: string
  paid: boolean
  daysPerYear: number | null
  archived: boolean
  requests: number
}

export interface LeaveYearChoice {
  year: number
  name: string
}

export interface LevelRow {
  level: number
  names: string[]
  done: boolean
  now: boolean
}

export interface MyConsent {
  given: boolean
  since: string | null
  withdrawnAt: string | null
  version: string
  text: string[]
  hasFace: boolean
}

export interface MyConsentInput {
  given: boolean
}

export interface MyDay {
  date: string
  symbol: string | null
  shift: string | null
  shiftStart: number | null
  shiftEnd: number | null
  timed: boolean
  isRest: boolean
  holiday: string | null
  leave: string | null
  onDuty: boolean
  punches: MyPunchMark[]
  late: number
  early: number
  excused: boolean
  work: number | null
  overtime: number
  corrected: boolean
  atWork: boolean
  employed: boolean
}

export interface MyDetails {
  name: string
  empNo: string
  photoId: string | null
  unit: string
  department: string | null
  designation: string | null
  grade: string | null
  category: string | null
  joinDate: string | null
  birthDate: string | null
  phone: string | null
  email: string | null
  fatherName: string | null
  address: string | null
  emergencyContact: string | null
  pfNo: string | null
  esiNo: string | null
  uan: string | null
  panNo: string | null
  aadhaarLast4: string | null
  bloodGroup: string | null
}

export interface MyLeave {
  typeId: number
  code: string
  name: string
  paid: boolean
  given: number | null
  taken: number
  waiting: number
  left: number | null
}

export interface MyMonth {
  month: string
  name: string
  mayPunch: boolean
  closed: boolean
  today: MyToday
  days: MyDay[]
  totals: MyTotals
  toDecide: number
}

export interface MyNote {
  note: string | null
}

export interface MyProfile {
  userName: string
  role: string
  details: MyDetails | null
  consent: MyConsent | null
  sessions: MySession[]
  passwordLength: number
}

export interface MyPunchDone {
  counted: boolean
  at: string
  why: string | null
}

export interface MyPunchMark {
  at: string
  direction: Direction
  source: PunchSource
  waiting: boolean
}

export interface MyPunchState {
  may: boolean
  consent: boolean
  blocked: string | null
  unit: string
  hasArea: boolean
  radius: number | null
  now: string
  day: string
  punches: MyPunchMark[]
}

export interface MyRequest {
  id: number
  kind: RequestKind
  state: RequestState
  cancelAsked: boolean
  firstDay: string
  lastDay: string
  halfDay: boolean
  days: number
  leaveTypeId: number | null
  leaveType: string | null
  inAt: string | null
  outAt: string | null
  shiftId: number | null
  shift: string | null
  reason: string
  createdAt: string
  waitsFor: string[]
  steps: RequestStepRow[]
  mayWithdraw: boolean
  mayAnswer: boolean
  mayAskCancel: boolean
}

export interface MyRequestsPage {
  rows: MyRequest[]
  total: number
  leave: MyLeave[]
  yearName: string
  toDecide: number
}

export interface MySession {
  id: string
  device: string
  address: string | null
  createdAt: string
  lastSeen: string
  this: boolean
}

export interface MyToday {
  day: MyDay
  soFar: number | null
  now: string
}

export interface MyTotals {
  present: number
  absent: number
  leave: number
  duty: number
  off: number
  late: number
  onePunch: number
  workMinutes: number
  overtimeMinutes: number
  paid: number
}

export interface RequestCheck {
  days: number
  daysOff: number
  balances: YearBalance[]
  waitsFor: string[]
  notes: string[]
}

export interface RequestDay {
  date: string
  symbol: string | null
  isRest: boolean
  holiday: string | null
  counts: boolean
  shift: string | null
  shiftStart: number | null
  shiftEnd: number | null
  punches: string[]
  late: number
  early: number
  work: number | null
}

export interface RequestDetail {
  row: RequestRow
  levels: LevelRow[]
  steps: RequestStepRow[]
  days: RequestDay[]
  balances: YearBalance[]
  away: AwayPerson[]
  colleagues: number
  closed: boolean
  mayRevoke: boolean
  passesTo: string[]
  notes: string[]
}

export interface RequestForInput {
  employeeId: number
  request: RequestInput
  approve: boolean
}

export interface RequestInput {
  kind: RequestKind
  firstDay: string | null
  lastDay: string | null
  halfDay: boolean
  leaveTypeId: number | null
  inAt: number | null
  outAt: number | null
  shiftId: number | null
  reason: string | null
}

export interface RequestRow {
  id: number
  kind: RequestKind
  state: RequestState
  cancelAsked: boolean
  employeeId: number
  name: string
  empNo: string
  photoId: string | null
  unit: string
  department: string | null
  firstDay: string
  lastDay: string
  halfDay: boolean
  days: number
  leaveCode: string | null
  leaveType: string | null
  inAt: string | null
  outAt: string | null
  shift: string | null
  reason: string
  createdAt: string
  since: string
  waitsFor: string[]
  mayDecide: boolean
  own: boolean
  context: RowContext
  decidedBy: string | null
  lastNote: string | null
}

export interface RequestStepRow {
  action: string
  by: string | null
  note: string | null
  at: string
}

export interface RowContext {
  punches: string[]
  shiftCode: string | null
  shiftStart: number | null
  shiftEnd: number | null
  late: number
  early: number
  leftAfter: number | null
  away: number
}

export interface TakenRow {
  requestId: number
  code: string
  firstDay: string
  lastDay: string
  days: number
  waiting: boolean
  reason: string
}

export interface YearBalance {
  year: number
  yearName: string
  left: number | null
  needed: number
  after: number | null
}

export interface YearlyRow {
  typeId: number
  code: string
  days: number
}
