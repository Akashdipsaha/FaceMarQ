import { LENGTH } from './vector.ts'

export type Hit = { person: number; score: number }

/** The faces this terminal may recognise. Comparing with all of them takes a few thousandths of a second for some thousand people. */
export class Gallery {
  private data = new Float32Array(0)
  private owner: number[] = []
  readonly size: number

  constructor(faces: readonly { person: number; vector: Float32Array }[]) {
    this.size = faces.length
    this.data = new Float32Array(faces.length * LENGTH)
    faces.forEach((f, i) => {
      this.data.set(f.vector, i * LENGTH)
      this.owner.push(f.person)
    })
  }

  /** The two people who are most alike, each by their best picture. */
  search(v: Float32Array): [Hit | null, Hit | null] {
    let first = null as Hit | null
    let second = null as Hit | null
    for (let i = 0, o = 0; i < this.size; i++, o += LENGTH) {
      let s = 0
      for (let k = 0; k < LENGTH; k++) s += v[k]! * this.data[o + k]!
      const person = this.owner[i]!
      if (first?.person === person) first.score = Math.max(first.score, s)
      else if (!first || s > first.score) ((second = first), (first = { person, score: s }))
      else if (!second || s > second.score) second = { person, score: s }
    }
    return [first, second]
  }
}
