// Made from the C# records of the server by "npm run types". Do not edit.

export type CallKind = 'Connected' | 'NotInstalled' | 'Retired' | 'Double' | 'NoNumber' | 'Silent' | 'Unreadable'
export type Direction = 'None' | 'In' | 'Out'
export type JobKind = 'SendPerson' | 'SendFace' | 'RemovePerson' | 'Enrol' | 'FetchFace' | 'ReadPunches' | 'RemoveManagers' | 'SetClock' | 'ReadInfo'
export type JobState = 'Waiting' | 'Sent' | 'Done' | 'Failed' | 'Cancelled'
export type PlaceOnTerminal = 'Ready' | 'NoFace' | 'Waiting' | 'Missing' | 'Extra' | 'Removing' | 'Failed' | 'LeftOut'
export type SendWhat = 'Automatic' | 'NameOnly' | 'Remove'
export type TerminalFamily = 'Fa' | 'Vf' | 'Kiosk'
export type TerminalMode = 'Automatic' | 'In' | 'Out'
export type TerminalState = 'Online' | 'Quiet' | 'Offline' | 'Never' | 'Retired'

export interface CallRow {
  kind: CallKind
  address: string
  serial: string | null
  name: string | null
  began: string | null
  at: string
  times: number
}

export interface CallsNow {
  since: string
  problems: string[]
  calls: CallRow[]
}

export interface Changed {
  count: number
}

export interface ContactChoice {
  id: number
  name: string
  phone: string | null
}

export interface InstallInput {
  serial: string | null
  family: TerminalFamily
  name: string | null
  unitId: number | null
  contactId: number | null
  mode: TerminalMode
  model: string | null
  alsoUnits: number[]
}

export interface JobInput {
  kind: JobKind
  from: string | null
  to: string | null
  all: boolean
}

export interface JobsInput {
  jobs: number[]
}

export interface LinkInfo {
  enabled: boolean
  port: number
  udpPort: number
  hasPassword: boolean
  addresses: ServerAddress[]
}

export interface PeopleInput {
  employees: number[]
}

export interface RemovalQuestion {
  people: number
  fresh: boolean
  names: string[]
  employees: number[]
}

export interface ReplaceInput {
  serial: string | null
  family: TerminalFamily
  model: string | null
}

export interface SendInput {
  employees: number[]
  terminals: number[]
  what: SendWhat
}

export interface SendPersonRow {
  id: number
  name: string
  empNo: string
  deviceNo: number | null
  unit: string
  department: string | null
  photoId: string | null
  faFace: boolean
  vfFace: boolean
  on: number
  withFace: number
  waiting: number
}

export interface SendResult {
  jobs: number
  people: number
  terminals: number
  withoutNumber: number
  withoutFace: number
}

export interface SerialInput {
  serial: string | null
}

export interface ServerAddress {
  address: string
  name: string
}

export interface SharingInput {
  name: string | null
  units: number[]
}

export interface SharingRow {
  id: number
  name: string
  units: UnitRef[]
  hiddenUnits: number
  people: number
  terminals: number
}

export interface TerminalDetail {
  terminal: TerminalRow
  address: string | null
  createdAt: string
  linkedAt: string | null
  contactId: number | null
  alsoUnits: UnitRef[]
  sharedWith: string[]
  memory: TerminalMemory
  removals: RemovalQuestion | null
  facesToFetch: number
  waitingPunches: number
}

export interface TerminalInput {
  name: string | null
  unitId: number | null
  contactId: number | null
  mode: TerminalMode
  model: string | null
  alsoUnits: number[]
}

export interface TerminalJobRow {
  id: number
  terminalId: number
  terminal: string
  kind: JobKind
  state: JobState
  employeeId: number | null
  person: string | null
  empNo: string | null
  photoId: string | null
  deviceNo: number | null
  startAt: string | null
  endAt: string | null
  attempts: number
  result: string | null
  by: string | null
  createdAt: string
  sentAt: string | null
  finishedAt: string | null
  nextTry: string | null
}

export interface TerminalJobsPage {
  rows: TerminalJobRow[]
  total: number
  open: number
  failed: number
}

export interface TerminalList {
  terminals: TerminalRow[]
  unknown: UnknownRow[]
  link: LinkInfo
}

export interface TerminalMemory {
  readAt: string | null
  firmware: string | null
  faces: number | null
  faceLimit: number | null
  records: number | null
  recordLimit: number | null
  managers: number | null
  strangers: number | null
}

export interface TerminalPeoplePage {
  rows: TerminalPersonRow[]
  total: number
  counts: Record<string, number>
}

export interface TerminalPersonRow {
  employeeId: number
  name: string
  empNo: string
  deviceNo: number | null
  unit: string
  department: string | null
  photoId: string | null
  place: PlaceOnTerminal
  hasFace: boolean
  faceReady: boolean
  guest: boolean
  problem: string | null
}

export interface TerminalPunchRow {
  id: number
  employeeId: number
  name: string
  empNo: string
  personPhotoId: string | null
  at: string
  direction: Direction
  photoId: string | null
  receivedAt: string
}

export interface TerminalRow {
  id: number
  serial: string
  name: string
  model: string | null
  family: TerminalFamily
  mode: TerminalMode
  unitId: number
  unit: string
  own: boolean
  state: TerminalState
  lastSeen: string | null
  lastPunchAt: string | null
  punchesToday: number
  people: number
  noFace: number
  missing: number
  extra: number
  openJobs: number
  failedJobs: number
  clockOffset: number | null
  contact: string | null
  contactPhone: string | null
  retiredAt: string | null
}

export interface UnitRef {
  id: number
  name: string
}

export interface UnknownRow {
  serial: string
  family: TerminalFamily
  address: string | null
  firstSeen: string
  lastSeen: string
}
