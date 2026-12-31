// Made from the C# records of the server by "npm run types". Do not edit.

export type CheckState = 'Ok' | 'Warning' | 'Stop'
export type PayrollRow = 'Person' | 'Day' | 'Punch'
export type ReportCell = 'Text' | 'Number' | 'Days' | 'Hours' | 'Minutes' | 'Date' | 'Time' | 'Moment' | 'Symbol' | 'Lines' | 'YesNo'
export type ScheduleRhythm = 'Daily' | 'Weekly' | 'Monthly'

export interface PayrollCheck {
  key: string
  state: CheckState
  title: string
  text: string
  count: number
  link: string | null
}

export interface PayrollColumn {
  field: string
  head: string
}

export interface PayrollExportInput {
  month: string
  units: number[] | null
  layout: string
  format: string
  accept: boolean
}

export interface PayrollExportRow {
  id: number
  at: string
  by: string
  month: string
  units: string
  layout: string
  format: string
  people: number
  paidDays: number
  withWarnings: boolean
}

export interface PayrollField {
  key: string
  head: string
  group: string
  help: string | null
}

export interface PayrollLayout {
  id: string
  name: string
  row: PayrollRow
  columns: PayrollColumn[]
  heads: boolean
  decimals: boolean
  digits: number
  separator: string
  dateFormat: string
  codes: Record<string, string>
}

export interface PayrollMonth {
  month: string
  checks: PayrollCheck[]
  people: number
  paidDays: number
  unpaidDays: number
  workMinutes: number
  overtimeMinutes: number
  last: PayrollExportRow | null
  changedSince: boolean
}

export interface PayrollSetup {
  layouts: PayrollLayout[]
  personFields: PayrollField[]
  dayFields: PayrollField[]
  punchFields: PayrollField[]
  symbols: ReportSymbol[]
}

export interface ReportChart {
  label: string
  stacked: boolean
  hours: boolean
  series: ReportSeries[]
  points: ReportPoint[]
}

export interface ReportColumn {
  key: string
  head: string
  type: ReportCell
  width: number
  help: string | null
  pinned: boolean
}

export interface ReportColumnChoice {
  key: string
  head: string
  help: string | null
  on: boolean
}

export interface ReportFigure {
  label: string
  value: number
  type: ReportCell
  tone: string | null
  detail: string | null
}

export interface ReportGallery {
  reports: ReportInfo[]
  favourites: string[]
  recent: string[]
  views: ReportView[]
  company: string
}

export interface ReportGroup {
  title: string
  first: number
  count: number
  totals: (unknown | null)[]
}

export interface ReportInfo {
  key: string
  title: string
  question: string
  about: string
  icon: string
  words: string
  period: string | null
  maxDays: number
  future: boolean
  hasShift: boolean
  show: ReportOption[]
  least: ReportLeast | null
  only: string | null
  per: ReportOption[]
  lines: ReportOption[]
  symbols: ReportOption[]
  groups: ReportOption[]
  group: string | null
  columns: ReportColumnChoice[]
  notes: ReportNote[]
}

export interface ReportLeast {
  label: string
  unit: string
  default: number
}

export interface ReportLine {
  person: number | null
  date: string | null
  cells: (unknown | null)[]
}

export interface ReportNote {
  term: string
  text: string
}

export interface ReportOption {
  value: string
  label: string
}

export interface ReportPage {
  from: string | null
  to: string | null
  columns: ReportColumn[]
  rows: ReportLine[]
  total: number
  people: number
  groups: ReportGroup[]
  totals: (unknown | null)[] | null
  figures: ReportFigure[]
  chart: ReportChart | null
  legend: ReportSymbol[]
  filters: string[]
  warning: string | null
}

export interface ReportPerson {
  id: number
  name: string
  empNo: string
  unit: string
}

export interface ReportPoint {
  label: string
  full: string
  values: number[]
}

export interface ReportScheduleInput {
  name: string | null
  report: string
  query: string | null
  rhythm: ScheduleRhythm
  day: number | null
  sendAt: number | null
  recipients: string[] | null
  format: string
  enabled: boolean
}

export interface ReportScheduleList {
  rows: ReportScheduleRow[]
  mailReady: boolean
}

export interface ReportScheduleRow {
  id: number
  name: string
  report: string
  reportTitle: string
  query: string
  covers: string
  rhythm: ScheduleRhythm
  day: number | null
  sendAt: number
  recipients: string[]
  format: string
  enabled: boolean
  owner: string
  mine: boolean
  next: string | null
  lastSent: string | null
  problem: string | null
  retryAt: string | null
}

export interface ReportSending {
  at: string
  action: string
  by: string
  detail: string | null
}

export interface ReportSeries {
  name: string
  tone: string
}

export interface ReportStarInput {
  report: string
  on: boolean
}

export interface ReportSymbol {
  symbol: string
  name: string
}

export interface ReportView {
  id: string
  name: string
  report: string
  query: string
}

export interface ReportViewInput {
  name: string | null
  report: string | null
  query: string | null
}
