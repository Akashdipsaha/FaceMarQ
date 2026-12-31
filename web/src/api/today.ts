// Made from the C# records of the server by "npm run types". Do not edit.

export type Direction = 'None' | 'In' | 'Out'
export type DocumentKind = 'PoliceCheck' | 'Medical' | 'Training' | 'GatePass' | 'Contract' | 'Licence' | 'Other'
export type Group = 'Present' | 'Away' | 'Untracked' | 'Holiday' | 'Rest' | 'NoData' | 'Due' | 'Absent'
export type IssueKind = 'UnknownNumber' | 'NotRecognised' | 'Blocked' | 'Left' | 'OutsideArea' | 'WrongClock' | 'MonthClosed'
export type TodoKind = 'Requests' | 'Unknown' | 'PhonePunches' | 'MissingPunch' | 'NewTerminal' | 'FailedJobs'

export interface DayBoard {
  date: string
  asOf: string
  running: boolean
  total: Tally
  units: PlaceTally[]
  departments: PlaceTally[]
}

export interface DayCourse {
  arrivals: number[]
  departures: number[]
  due: number[]
  shifts: ShiftFlow[]
}

export interface EndingDocument {
  id: number
  employeeId: number
  name: string
  empNo: string
  photoId: string | null
  unit: string
  kind: DocumentKind
  validUntil: string
}

export interface EndingDocuments {
  people: number
  rows: EndingDocument[]
}

export interface GroupPerson {
  employeeId: number
  name: string
  empNo: string
  photoId: string | null
  unit: string
  department: string | null
  shift: string | null
  firstIn: string | null
  detail: string | null
}

export interface InsideList {
  asOf: string
  complete: boolean
  people: InsidePerson[]
}

export interface InsideNow {
  asOf: string
  count: number
  complete: boolean
  units: PlaceCount[]
}

export interface InsidePerson {
  employeeId: number
  name: string
  empNo: string
  photoId: string | null
  department: string | null
  phone: string | null
  unitId: number
  unit: string
  terminal: string | null
  since: string
}

export interface LatePerson {
  employeeId: number
  name: string
  empNo: string
  photoId: string | null
  unit: string
  department: string | null
  shift: string | null
  firstIn: string | null
  lateMinutes: number
}

export interface LivePage {
  asOf: string
  arrived: number
  inside: number
  rows: LivePunch[]
}

export interface LivePunch {
  key: string
  at: string
  employeeId: number | null
  name: string | null
  empNo: string | null
  photoId: string | null
  unit: string | null
  department: string | null
  terminal: string | null
  direction: Direction
  lateMinutes: number
  refused: IssueKind | null
}

export interface Occasion {
  employeeId: number
  name: string
  empNo: string
  photoId: string | null
  unit: string
  date: string
  birthday: boolean
  years: number
}

export interface PlaceCount {
  id: number
  name: string
  count: number
}

export interface PlaceTally {
  id: number | null
  name: string
  tally: Tally
}

export interface ShiftFlow {
  code: string
  startsAt: number
  endsAt: number
  expected: number
  present: number
}

export interface SilentTerminal {
  id: number
  name: string
  unit: string
  lastSeen: string | null
  people: number
  contact: string | null
  phone: string | null
}

export interface Tally {
  people: number
  present: number
  away: number
  untracked: number
  holiday: number
  rest: number
  noData: number
  due: number
  absent: number
  late: number
  leftEarly: number
  onePunch: number
  atWork: number
  rate: number | null
}

export interface TerminalWatch {
  total: number
  online: number
  silent: SilentTerminal[]
}

export interface Todo {
  kind: TodoKind
  count: number
  since: string | null
}

export interface TrendDay {
  date: string
  present: number
  absent: number
  rate: number | null
  presentBefore: number | null
  rateBefore: number | null
}
