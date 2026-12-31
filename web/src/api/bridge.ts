// Made from the C# records of the server by "npm run types". Do not edit.

export type ImportState = 'Running' | 'Done' | 'Stopped' | 'Failed'
export type StageState = 'Waiting' | 'Running' | 'Done' | 'Skipped'

export interface Agreement {
  from: string
  to: string
  people: number
  days: number
  same: number
  differences: AgreementLine[]
}

export interface AgreementLine {
  what: string
  days: number
  example: string | null
}

export interface CopyChoices {
  from: string | null
  keepUntil: string
  faces: boolean
  punches: boolean
  fixClock: boolean
  days: boolean
  users: boolean
  photos: boolean
}

export interface CopyConnect {
  server: string | null
  database: string | null
  user: string | null
  password: string | null
  checkCertificate: boolean
}

export interface CopyFound {
  at: string
  units: number
  people: number
  active: number
  terminals: number
  punches: number
  firstPunch: string | null
  lastPunch: string | null
}

export interface CopyLogin {
  server: string
  database: string
  user: string
  checkCertificate: boolean
}

export interface CopyResult {
  state: ImportState
  startedAt: string
  finishedAt: string | null
  message: string | null
  counts: ImportCount[]
  months: MonthCheck[]
  agreement: Agreement | null
  notes: ImportNote[]
}

export interface CopyRun {
  startedAt: string
  stopping: boolean
  stages: CopyStage[]
}

export interface CopyStage {
  title: string
  state: StageState
  done: number
  total: number
}

export interface CopyState {
  login: CopyLogin | null
  found: CopyFound | null
  choices: CopyChoices
  lastClosedMonth: string
  run: CopyRun | null
  result: CopyResult | null
  follow: FollowState
  before: number
}

export interface FollowChange {
  on: boolean
  minutes: number
}

export interface FollowState {
  on: boolean
  minutes: number
  lastGood: string | null
  lastTry: string | null
  problem: string | null
  newPunches: number
  changedRecords: number
}

export interface ImportCount {
  name: string
  read: number
  added: number
  changed: number
  same: number
  left: number
}

export interface ImportNote {
  key: string
  title: string
  meaning: string
  decide: boolean
  total: number
  lines: ImportNoteLine[]
}

export interface ImportNoteLine {
  text: string
  detail: string | null
  link: string | null
}

export interface MonthCheck {
  month: string
  old: MonthSums
  here: MonthSums
}

export interface MonthSums {
  days: number
  present: number
  absent: number
  onePunch: number
  late: number
  early: number
  workMinutes: number
  overtimeMinutes: number
}
