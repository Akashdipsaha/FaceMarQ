import { type ComponentType, lazy, type ReactNode, Suspense, Component, useEffect, useState } from 'react'
import { matchPath, Navigate, Route, Routes } from 'react-router'
import type { SignInState } from '@/api/platform'
import { setZone } from '@/lib/dates'
import { Button, Empty, Page, Skeleton, Spinner } from '@/ui'
import { useApi } from './api'
import { FirstAccount, NewPassword, SignIn } from './Gate'
import { type Area, areas, menuOf, type Screen, screens, screensFor } from './screens'
import { SessionProvider, useSession } from './session'
import { Shell } from './Shell'

// A page whose code is here is drawn at once. `lazy` alone would show the outline for a moment even then.
const ready = new Map<string, ComponentType>()
const waiting = new Map<string, ComponentType>()
const load = (s: Screen) =>
  s.load().then((m) => {
    ready.set(s.path, m.default)
    return m
  })
const pageOf = (s: Screen) => ready.get(s.path) ?? waiting.get(s.path) ?? waiting.set(s.path, lazy(() => load(s))).get(s.path)!
/** Fetches the code of the page at this address. Nothing to wait for when it is here already. */
export function prepare(path: string): Promise<unknown> | null {
  const s = screens.find((x) => matchPath(`/${x.path}`, path))
  return !s || ready.has(s.path) ? null : load(s).catch(() => null)
}
const openScreens = screens.filter((s) => s.bare)

export function App() {
  return (
    <Routes>
      {/* the punch terminal signs in with its own key, not with a person's account */}
      {openScreens.map((s) => (
        <Route key={s.path} path={s.path} element={<Guard><Draw screen={s} /></Guard>} />
      ))}
      <Route path="*" element={<Signed />} />
    </Routes>
  )
}

/** Chooses when it is drawn, not when the routes are listed: by then the code has arrived. */
function Draw({ screen }: { screen: Screen }) {
  const [P] = useState(() => pageOf(screen))
  return <P />
}

function Signed() {
  const { data, error, refetch } = useApi<SignInState>('auth/state')
  if (!data)
    return (
      <div className="fill-window">
        {error ? (
          <Empty icon="cloud-slash" title="FaceMarQ cannot be reached" action={<Button onClick={() => void refetch()}>Try again</Button>}>
            {error.message}
          </Empty>
        ) : (
          <Spinner size={28} />
        )}
      </div>
    )
  setZone(data.zone)
  if (data.needsSetup) return <FirstAccount state={data} />
  if (!data.me) return <SignIn state={data} />
  if (data.me.mustChangePassword) return <NewPassword />
  return (
    <SessionProvider me={data.me} company={data.company}>
      <Shell>
        <Pages />
      </Shell>
    </SessionProvider>
  )
}

function Pages() {
  const me = useSession()
  const mine = screensFor(me).filter((s) => !s.bare)
  // fetch the code of the other pages while nothing else happens, one after the other
  useEffect(() => {
    let stopped = false
    const next = async () => {
      for (const s of mine) {
        if (stopped) return
        if (!ready.has(s.path)) await load(s).catch(() => null)
        await new Promise((r) => setTimeout(r, 60))
      }
    }
    const t = setTimeout(() => void next(), 1500)
    return () => {
      stopped = true
      clearTimeout(t)
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [me.role])
  const home = (Object.keys(areas) as Area[]).flatMap((a) => (a === 'me' && me.employeeId == null ? [] : menuOf(a))).find((s) => mine.includes(s))
  return (
    <Routes>
      {mine.map((s) => (
        <Route key={s.path} path={s.path} element={<Guard key={s.path}><Draw screen={s} /></Guard>} />
      ))}
      {/* a page somebody may not see must not be taken for one with a number in its address */}
      {screens.filter((s) => !s.bare && !mine.includes(s)).map((s) => (
        <Route key={s.path} path={s.path} element={<NotHere />} />
      ))}
      <Route path="/" element={home ? <Navigate to={`/${home.path}`} replace /> : <Nothing title="Nothing to show yet">Your account has no permissions yet. Ask your administrator.</Nothing>} />
      <Route path="*" element={<NotHere />} />
    </Routes>
  )
}

const Nothing = ({ title, children }: { title: string; children: string }) => (
  <Page title="FaceMarQ">
    <Empty icon="map-trifold" title={title} action={<Button to="/">To the start page</Button>}>
      {children}
    </Empty>
  </Page>
)

const NotHere = () => <Nothing title="This page is not here">It may have moved, or you may not be allowed to see it.</Nothing>

/** Keeps the menu usable when one page breaks, and shows its outline while it loads. */
class Guard extends Component<{ children: ReactNode }, { failed: boolean }> {
  state = { failed: false }
  static getDerivedStateFromError = () => ({ failed: true })
  render() {
    if (this.state.failed)
      return (
        <div className="fill-window">
          <Empty icon="warning-circle" title="This page stopped working" action={<Button onClick={() => location.reload()}>Load it again</Button>}>
            If it keeps happening, tell your administrator what you were doing.
          </Empty>
        </div>
      )
    return (
      <Suspense
        fallback={
          <div className="page">
            <Skeleton w={220} h={30} />
            <Skeleton h={320} r={12} />
          </div>
        }
      >
        {this.props.children}
      </Suspense>
    )
  }
}
