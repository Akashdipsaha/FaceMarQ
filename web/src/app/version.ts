import { beingEdited } from '@/ui'

/** Every answer of the server carries a sign of its version. The pages here belong to the first one seen. */
let mine: string | null = null
let old = false
export const heard = (sign: string | null) => {
  mine ??= sign
  if (sign && sign !== mine) old = true
}
/** The server runs a newer version than this page. */
export const outdated = () => old

let coming = false
/** Loads the page again as soon as the server answers and nobody is in the middle of typing something. */
export async function startAgain() {
  if (coming) return
  coming = true
  for (;;) {
    if (!beingEdited() && (await fetch('/health', { cache: 'no-store' }).then((r) => r.ok, () => false))) return location.reload()
    await new Promise((r) => setTimeout(r, 2000))
  }
}
