// Made from the C# records of the server by "npm run types". Do not edit.

export type Direction = 'None' | 'In' | 'Out'
export type FaceState = 'Missing' | 'OnWall' | 'Enrolled' | 'Withdrawn'
export type KioskAnswer = 'Counted' | 'Waiting' | 'Repeat' | 'NotSame' | 'UnknownNumber' | 'WrongPin' | 'Locked' | 'SeeOffice'
export type KioskPhase = 'Unpaired' | 'Online' | 'Offline'
export type TerminalMode = 'Automatic' | 'In' | 'Out'

export interface ConsentInput {
  language: string | null
}

export interface ConsentState {
  given: boolean
  version: string | null
  language: string | null
  givenAt: string | null
  withdrawnAt: string | null
  recordedBy: string | null
}

export interface ConsentText {
  language: string
  name: string
  title: string
  points: string[]
  agree: string
}

export interface ConsentTexts {
  version: string
  languages: ConsentText[]
}

export interface FacePersonRow {
  id: number
  name: string
  empNo: string
  unit: string
  department: string | null
  photoId: string | null
  state: FaceState
  faces: number
  since: string | null
  source: string | null
}

export interface FaceSummary {
  people: number
  enrolled: number
  missing: number
  onWall: number
  withdrawn: number
}

export interface FaceVectors {
  vectors: string[]
}

export interface KioskBeat {
  now: string
  queued: number
  frameTime: number | null
  camera: boolean
  faces: number
}

export interface KioskFace {
  id: number
  vector: string
}

export interface KioskFaceIds {
  ids: number[]
}

export interface KioskHealth {
  queued: number
  clockOffset: number
  frameTime: number | null
  camera: boolean
  faces: number
}

export interface KioskHello {
  paired: boolean
  state: KioskState | null
}

export interface KioskInput {
  name: string | null
  unitId: number | null
  mode: TerminalMode
}

export interface KioskPeople {
  version: string
  people: KioskPerson[]
}

export interface KioskPerson {
  id: number
  name: string
  blocked: boolean
  faces: number[]
}

export interface KioskPunch {
  key: string
  at: string
  sure: boolean
  kept: boolean
  personId: number | null
  vector: string | null
  number: string | null
  pin: string | null
  photo: string | null
}

export interface KioskPunches {
  now: string
  punches: KioskPunch[]
}

export interface KioskResult {
  key: string
  answer: KioskAnswer
  name: string | null
  at: string | null
  direction: Direction
}

export interface KioskRow {
  id: number
  name: string
  unitId: number
  unit: string
  mode: TerminalMode
  device: string | null
  phase: KioskPhase
  lastSeen: string | null
  lastPunchAt: string | null
  people: number
  withFace: number
  serviceCode: string | null
  health: KioskHealth | null
  alsoUnits: string[]
}

export interface KioskState {
  name: string
  unit: string
  company: string
  mode: TerminalMode
  now: string
  zone: string
  match: number
  margin: number
  live: boolean
  people: string
  serviceSalt: string
  serviceHash: string
}

export interface NewFace {
  vector: string
  photo: string
  quality: number
}

export interface PairInput {
  code: string | null
  device: string | null
}

export interface PairingCode {
  id: number
  code: string
  until: string
  address: string | null
}

export interface PersonFaces {
  id: number
  name: string
  empNo: string
  active: boolean
  hasPhoto: boolean
  consent: ConsentState
  faces: StoredFace[]
  wallTerminals: number
}

export interface SameFace {
  id: number | null
  name: string | null
  empNo: string | null
  unit: string | null
  photoId: string | null
  score: number
}

export interface StoreFaces {
  faces: NewFace[]
  fromCamera: boolean
  asPhoto: boolean
  althoughSame: boolean
}

export interface StoredFace {
  id: number
  photoId: string | null
  quality: number
  source: string
  createdAt: string
  by: string | null
  current: boolean
}
