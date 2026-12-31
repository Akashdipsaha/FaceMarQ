import { flushSync } from 'react-dom'
import { createBrowserRouter, redirect, ScrollRestoration } from 'react-router'
import { queries } from './api'
import { App, prepare } from './App'

const pause = (ms: number) => new Promise((r) => setTimeout(r, ms))

/** Waits until nothing the page needs for its first look is still on its way, but never long. */
async function complete() {
  const waiting = () => queries.isFetching({ predicate: (q) => q.state.data === undefined })
  for (let quiet = 0, t = 0; quiet < 2 && t < 30; t++) {
    // React starts the requests of a page after painting it, and nothing is painted now: ask it to start them already
    flushSync(() => {})
    await pause(16)
    quiet = waiting() ? 0 : quiet + 1
  }
}

// The browser shows a still picture of the old page until the promise is done, then fades to the new one. Waiting for the
// data in there means that nobody sees a half-filled page rearrange itself.
if ('startViewTransition' in document) {
  const start = document.startViewTransition.bind(document) as (update: () => unknown) => ViewTransition
  document.startViewTransition = ((update: () => unknown) =>
    start(async () => {
      const before = scrollY
      await update()
      await complete()
      document.documentElement.style.setProperty('--from', `${scrollY - before}px`)
    })) as typeof document.startViewTransition
}

// a new page starts at its top, and going back returns to where one was
const screen = (
  <>
    <App />
    <ScrollRestoration />
  </>
)
export const router = createBrowserRouter([
  // links that were stored before devices had their present name, for example in the result of an import
  { path: '/terminals/*', loader: ({ request }) => redirect(request.url.slice(new URL(request.url).origin.length).replace('/terminals', '/devices')) },
  { path: '*', element: screen },
])

// every move to another page fades; filters that are kept in the address do not
const go = router.navigate.bind(router) as (to: unknown, o?: object) => Promise<void>
router.navigate = ((to: unknown, o?: object) => {
  const path = typeof to === 'string' ? to.split(/[?#]/)[0] : (to as { pathname?: string } | null)?.pathname
  if (typeof to !== 'number' && (!path || path === location.pathname)) return go(to, { ...o, preventScrollReset: true })
  const move = () => go(to, { ...o, viewTransition: true })
  const code = path ? prepare(path) : null
  return code ? Promise.race([code, pause(400)]).then(move) : move()
}) as typeof router.navigate
