import { useSyncExternalStore } from 'react'
import { flushSync } from 'react-dom'
import { closeLive, openLive } from './live'

// The server reads the choice from this cookie, also for downloads. It ends with the browser, so nobody starts the next
// day with half of the company missing.
const COOKIE = 'fm_focus'
const read = () => Number(document.cookie.match(/(?:^|; )fm_focus=(\d+)/)?.[1] ?? 0)
const listeners = new Set<() => void>()
const others = 'BroadcastChannel' in window ? new BroadcastChannel(COOKIE) : null
const tell = () => {
  // what happens at the gates is sent for the chosen unit only
  closeLive()
  openLive()
  flushSync(() => {
    for (const l of listeners) l()
  })
}
// the cookie counts for all tabs, so they all have to show it
others?.addEventListener('message', tell)

export function setFocus(id: number) {
  if (id === read()) return
  document.cookie = `${COOKIE}=${id || ''}; path=/; samesite=lax${id ? '' : '; max-age=0'}`
  others?.postMessage(id)
  // fades like a move to another page, and only when the new figures are there
  if ('startViewTransition' in document) document.startViewTransition(tell)
  else tell()
}

/** The company or unit chosen at the top of the page. 0: all of them. */
export const useFocus = () =>
  useSyncExternalStore((l) => {
    listeners.add(l)
    return () => void listeners.delete(l)
  }, read)

const AREAS = ['today', 'time', 'people', 'faces', 'terminals', 'reports', 'requests']
/** Belongs at the end of a query key: an answer for one unit must never be taken for that of another. */
export function useFocusKey(area: string | undefined) {
  const focus = useFocus()
  return area && AREAS.includes(area) ? focus : 0
}
