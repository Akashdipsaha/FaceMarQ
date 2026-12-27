import { useMemo } from 'react'
import { useSearchParams } from 'react-router'

const many = ['unit', 'department', 'designation', 'grade', 'batch', 'category'] as const
const one = ['q', 'state', 'rule', 'noFace', 'neverPunched', 'notSeen', 'documents', 'joinedFrom', 'leftFrom', 'onlyUnit', 'sort', 'desc'] as const
type Many = (typeof many)[number]
type One = (typeof one)[number]
export type Filters = Record<Many, number[]> & Partial<Record<One, string>>
export type FilterPatch = Partial<Record<Many, number[]>> & Partial<Record<One | 'page' | 'view' | 'size', string | null>>

/** The directory's filters live in the address, so a list can be bookmarked and sent to someone. */
export function useFilters() {
  const [params, setParams] = useSearchParams()
  const text = params.toString()
  const filters = useMemo(() => {
    const p = new URLSearchParams(text)
    const f = Object.fromEntries(many.map((k) => [k, p.getAll(k).map(Number).filter(Boolean)])) as unknown as Filters
    for (const k of one) if (p.get(k)) f[k] = p.get(k)!
    return f
  }, [text])
  const change = (patch: FilterPatch) =>
    setParams(
      (before) => {
        const next = new URLSearchParams(before)
        // another filter means another list, so it starts at its first page
        if (!('page' in patch) && !('view' in patch)) next.delete('page')
        for (const [k, v] of Object.entries(patch)) {
          next.delete(k)
          if (Array.isArray(v)) for (const x of v) next.append(k, String(x))
          else if (v != null && v !== '') next.set(k, v)
        }
        return next
      },
      { replace: true },
    )
  return { filters, change, page: Math.max(1, Number(params.get('page')) || 1), size: Number(params.get('size')) || 50, grid: params.get('view') === 'photos' }
}
