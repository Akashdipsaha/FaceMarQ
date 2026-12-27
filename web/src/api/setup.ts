// Made from the C# records of the server by "npm run types". Do not edit.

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
