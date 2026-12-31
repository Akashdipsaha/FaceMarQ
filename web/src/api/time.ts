// Made from the C# records of the server by "npm run types". Do not edit.

export type CorrectionAction = 'Added' | 'Moved' | 'Removed'
export type DayCode = 'Absent' | 'Present' | 'OnePunch' | 'HalfDay' | 'OnDuty'
export type Direction = 'None' | 'In' | 'Out'
export type FillMode = 'Times' | 'FromShift'
export type HoursMode = 'FirstInToLastOut' | 'EveryPair' | 'FirstToLastPunch'
export type IssueKind = 'UnknownNumber' | 'NotRecognised' | 'Blocked' | 'Left' | 'OutsideArea' | 'WrongClock' | 'MonthClosed'
export type IssueState = 'Open' | 'Accepted' | 'Ignored'
export type MusterView = 'Symbol' | 'Shift' | 'InOut' | 'Hours' | 'Overtime' | 'LateEarly'
export type OvertimeBasis = 'ByHoursMode' | 'AfterShift' | 'BeforeAndAfter'
export type PunchChangeKind = 'Add' | 'Move' | 'Remove' | 'PutBack'
export type PunchSource = 'Terminal' | 'Kiosk' | 'Phone' | 'Manual' | 'Import'
export type PunchState = 'Counted' | 'Waiting' | 'Refused' | 'Removed'
export type RegisterState = 'All' | 'Present' | 'AtWork' | 'Absent' | 'Due' | 'NoData' | 'Untracked' | 'Late' | 'LeftEarly' | 'SinglePunch' | 'Overtime' | 'DayOff' | 'OnLeave' | 'Corrected'
export type RequestKind = 'Leave' | 'MissedPunch' | 'LateOrEarly' | 'Duty' | 'ShiftChange'
export type ShiftMode = 'Fixed' | 'Flexible' | 'Auto'
export type VerifiedBy = 'Unknown' | 'Face' | 'Card' | 'Finger' | 'Pin'

export interface AcceptInput {
  ids: number[]
  employeeId: number | null
  at: string | null
  reason: string | null
  sameNumber: boolean
}

export interface AllowanceRow {
  requestId: number
  kind: RequestKind
  leaveType: string | null
  leaveDays: number
  onDuty: boolean
  excused: boolean
  reason: string
}

export interface AutoGroupInput {
  name: string | null
  defaultShiftId: number
  windows: WindowRow[]
  outLimits: OutLimitRow[]
}

export interface AutoGroupRow {
  id: number
  name: string
  defaultShiftId: number
  windows: WindowRow[]
  outLimits: OutLimitRow[]
  people: number
}

export interface AutoTestInput {
  at: number
  defaultShiftId: number
  windows: WindowRow[]
  outLimits: OutLimitRow[]
}

export interface AutoTestResult {
  shiftId: number | null
  inWindow: boolean
  dayBefore: boolean
  lateMinutes: number
  outUntil: number | null
}

export interface AwayRow {
  employeeId: number
  name: string
  empNo: string
  photoId: string | null
  unit: string
  department: string | null
  phone: string | null
  lastDay: string | null
  days: number
}

export interface BulkCorrectionInput {
  days: BulkDay[]
  mode: FillMode
  inAt: number | null
  outAt: number | null
  reason: string | null
  preview: boolean
}

export interface BulkCorrectionResult {
  rows: BulkResultRow[]
  changed: number
}

export interface BulkDay {
  employeeId: number
  date: string
}

export interface BulkResultRow {
  employeeId: number
  name: string
  empNo: string
  date: string
  added: string[]
  before: string | null
  after: string | null
  workBefore: number | null
  workAfter: number | null
  problem: string | null
}

export interface CalendarInput {
  name: string | null
  archived: boolean
  replaceWith: number | null
}

export interface CalendarRow {
  id: number
  name: string
  archived: boolean
  holidays: number
  people: number
  own: number
}

export interface CalendarUnit {
  id: number
  name: string
  type: string
  calendarId: number | null
  people: number
}

export interface CloseInput {
  unitIds: number[]
  month: string
  note: string | null
}

export interface ClosingEvent {
  at: string
  action: string
  by: string
  reason: string | null
}

export interface ClosingMonth {
  month: string
  over: boolean
  units: ClosingRow[]
}

export interface ClosingRow {
  unitId: number
  unit: string
  type: string
  people: number
  requests: number
  issues: number
  waiting: number
  single: number
  silent: SilentTerminal[]
  closedAt: string | null
  closedBy: string | null
}

export interface CorrectionInput {
  employeeId: number
  date: string
  changes: PunchChange[]
  reason: string | null
  preview: boolean
}

export interface CorrectionResult {
  days: DayChange[]
}

export interface CorrectionRow {
  id: number
  date: string
  action: CorrectionAction
  oldAt: string | null
  newAt: string | null
  reason: string
  by: string | null
  createdAt: string
  requestId: number | null
}

export interface Counted {
  count: number
}

export interface DayChange {
  date: string
  before: DayFigures | null
  after: DayFigures | null
}

export interface DayDetail {
  person: PersonHead
  date: string
  day: DayRow | null
  shift: ShiftInfo | null
  rule: RuleInfo | null
  onRoster: boolean
  holiday: string | null
  punches: PunchRow[]
  corrections: CorrectionRow[]
  allowances: AllowanceRow[]
  closed: boolean
}

export interface DayFigures {
  date: string
  shift: string | null
  firstIn: string | null
  lastPunch: string | null
  punches: number
  workMinutes: number | null
  lateMinutes: number
  earlyMinutes: number
  overtimeMinutes: number
  symbol: string
  pay: number
}

export interface DayRow {
  employeeId: number
  date: string
  shift: string | null
  shiftStart: number | null
  shiftEnd: number | null
  timed: boolean
  firstIn: string | null
  lastOut: string | null
  lastPunch: string | null
  punches: PunchMark[]
  lateMinutes: number
  earlyMinutes: number
  excused: boolean
  workMinutes: number | null
  overtimeMinutes: number
  pay: number
  symbol: string
  code: DayCode
  isRest: boolean
  isHoliday: boolean
  leave: string | null
  leaveDays: number
  corrected: boolean
  atWork: boolean
}

export interface DayTotal {
  date: string
  present: number
  absent: number
  people: number
}

export interface DecideInput {
  ids: number[]
  accept: boolean
  note: string | null
}

export interface ExceptionCounts {
  issues: number
  waiting: number
  single: number
}

export interface HolidayInput {
  name: string | null
  date: string | null
  calendarIds: number[]
}

export interface HolidayRow {
  id: number
  name: string
  date: string
  calendarIds: number[]
}

export interface HolidaySuggestion {
  name: string
  date: string | null
  fixed: boolean
}

export interface HolidayYear {
  year: number
  calendars: CalendarRow[]
  holidays: HolidayRow[]
  units: CalendarUnit[]
  peopleWithout: number
}

export interface HourSpan {
  from: number
  to: number
}

export interface IgnoreInput {
  ids: number[]
  reason: string | null
  sameNumber: boolean
}

export interface IssueRow {
  id: number
  at: string
  kind: IssueKind
  state: IssueState
  deviceNo: number | null
  name: string | null
  terminal: string | null
  unit: string | null
  employeeId: number | null
  employee: string | null
  empNo: string | null
  photoId: string | null
  note: string | null
  hint: PersonHint | null
  sameNumber: number
  handledBy: string | null
  handledAt: string | null
}

export interface MusterPage {
  rows: MusterRow[]
  total: number
  days: DayTotal[]
  closedFor: string[]
}

export interface MusterRow {
  employeeId: number
  name: string
  empNo: string
  photoId: string | null
  unit: string
  department: string | null
  symbols: (string | null)[]
  values: (string | null)[] | null
  corrected: number[]
  totals: DayTotals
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

export interface Neighbour {
  id: number
  name: string
}

export interface OutLimitRow {
  shiftId: number
  minutes: number
}

export interface OvertimeSetup {
  basis: OvertimeBasis
  minimum: number
  slabs: SlabRow[]
}

export interface PatternStep {
  shiftId: number | null
  isRest: boolean
}

export interface PersonHead {
  id: number
  name: string
  empNo: string
  photoId: string | null
  unit: string
  department: string | null
  designation: string | null
}

export interface PersonHint {
  id: number
  name: string
  empNo: string
}

export interface PersonMonth {
  person: PersonHead
  days: DayRow[]
  totals: DayTotals
  corrections: CorrectionRow[]
  before: Neighbour | null
  after: Neighbour | null
  closed: boolean
}

export interface PunchChange {
  action: PunchChangeKind
  punchId: number | null
  at: string | null
}

export interface PunchMark {
  at: string
  direction: Direction
  manual: boolean
}

export interface PunchRow {
  id: number
  at: string
  direction: Direction
  state: PunchState
  source: PunchSource
  terminal: string | null
  verified: VerifiedBy
  score: number | null
  photoId: string | null
  note: string | null
  by: string | null
  receivedAt: string
  movedTo: string | null
}

export interface RecalculateInput {
  from: string
  to: string | null
  unitIds: number[] | null
  shiftId: number | null
  autoGroupId: number | null
  calendarIds: number[] | null
}

export interface RegisterPage {
  rows: RegisterRow[]
  total: number
  counts: StateCount[]
  closedFor: string[]
  hours: HourSpan
}

export interface RegisterRow {
  employeeId: number
  name: string
  empNo: string
  photoId: string | null
  unit: string
  department: string | null
  day: DayRow
}

export interface RosterChange {
  employeeId: number
  date: string
  shiftId: number | null
  isRest: boolean
  clear: boolean
}

export interface RosterCopy {
  people: number[]
  week: string
  weeks: number
}

export interface RosterInput {
  changes: RosterChange[]
}

export interface RosterLeave {
  day: number
  code: string
}

export interface RosterMark {
  day: number
  shiftId: number | null
  isRest: boolean
}

export interface RosterPattern {
  name: string | null
  steps: PatternStep[]
  everyDays: number
  keepRest: boolean
}

export interface RosterProposal {
  changes: RosterChange[]
  people: number
  skipped: number
  errors: string[]
}

export interface RosterRotate {
  people: number[]
  pattern: RosterPattern
  from: string
  to: string
  continueEach: boolean
}

export interface RosterRow {
  employeeId: number
  name: string
  empNo: string
  photoId: string | null
  unit: string
  department: string | null
  shifts: (number | null)[]
  flags: number[]
  set: RosterMark[]
  leave: RosterLeave[]
}

export interface RosterSaved {
  days: number
  people: number
  taskId: number | null
}

export interface RuleInfo {
  mode: ShiftMode
  autoGroup: string | null
  hours: HoursMode
  lateApplies: boolean
  overtimeApplies: boolean
  onePunchIsEnough: boolean
  earlyArrivalCounts: boolean
}

export interface SetupSaved {
  id: number
  recalculate: boolean
}

export interface ShiftInfo {
  id: number
  code: string
  name: string
  startsAt: number
  endsAt: number
  lateAfter: number | null
  lateFrom: number | null
  earlyBefore: number | null
}

export interface ShiftInput {
  code: string | null
  name: string | null
  timed: boolean
  startsAt: number | null
  endsAt: number | null
  lateAfter: number | null
  lateFrom: number | null
  earlyBefore: number | null
  archived: boolean
}

export interface ShiftRow {
  id: number
  code: string
  name: string
  startsAt: number
  endsAt: number
  lateAfter: number | null
  lateFrom: number | null
  earlyBefore: number | null
  archived: boolean
  people: number
  groups: string[]
}

export interface SilentTerminal {
  name: string
  lastSeen: string | null
}

export interface SlabRow {
  from: number
  to: number
  counts: number
}

export interface StateCount {
  state: RegisterState
  count: number
}

export interface TaskStarted {
  taskId: number
  people: number
}

export interface UnitCalendar {
  unitId: number
  calendarId: number | null
}

export interface WaitingRow {
  id: number
  employeeId: number
  name: string
  empNo: string
  unit: string
  at: string
  source: PunchSource
  photoId: string | null
  score: number | null
  note: string | null
  metres: number | null
  allowed: number | null
}

export interface WindowRow {
  from: number
  to: number
  shiftId: number
}
