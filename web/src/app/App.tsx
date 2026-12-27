import { type ComponentType, lazy, type ReactNode, Suspense, Component } from 'react'
import { Navigate, Route, Routes } from 'react-router'
import type { SignInState } from '@/api/platform'
import { Button, Empty, Page, Skeleton, Spinner } from '@/ui'
import { useApi } from './api'
import { FirstAccount, NewPassword, SignIn } from './Gate'
import { type Area, areas, menuOf, type Screen, screens } from './screens'
import { SessionProvider, useSession } from './session'
import { Shell } from './Shell'

const loaded = new Map<string, ComponentType>()
const pageOf = (s: Screen) => loaded.get(s.path) ?? loaded.set(s.path, lazy(s.load)).get(s.path)!
const openScreens = screens.filter((s) => s.bare)

export function App() {
  return (
    <Routes>
      {/* the punch terminal signs in with its own key, not with a person's account */}
      {openScreens.map((s) => (
        <Route key={s.path} path={s.path} element={<Guard>{draw(s)}</Guard>} />
      ))}
      <Route path="*" element={<Signed />} />
    </Routes>
  )
}

function draw(s: Screen) {
  const P = pageOf(s)
  return <P />
}

function Signed() {
  const { data, error, refetch } = useApi<SignInState>('auth/state')
  if (!data)
    return (
      <div className="fill-window">
        {error ? (
          <Empty icon="cloud-slash" title="FaceMarq cannot be reached" action={<Button onClick={() => void refetch()}>Try again</Button>}>
            {error.message}
          </Empty>
        ) : (
          <Spinner size={28} />
        )}
      </div>
    )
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
  const mine = screens.filter((s) => !s.bare && me.can(...(s.needs ?? [])))
  const home = (Object.keys(areas) as Area[]).flatMap((a) => (a === 'me' && me.employeeId == null ? [] : menuOf(a))).find((s) => mine.includes(s))
  return (
    <Routes>
      {mine.map((s) => (
        <Route key={s.path} path={s.path} element={<Guard key={s.path}>{draw(s)}</Guard>} />
      ))}
      <Route path="/" element={home ? <Navigate to={`/${home.path}`} replace /> : <Nothing title="Nothing to show yet">Your account has no permissions yet. Ask your administrator.</Nothing>} />
      <Route path="*" element={<Nothing title="This page is not here">It may have moved, or you may not be allowed to see it.</Nothing>} />
    </Routes>
  )
}

const Nothing = ({ title, children }: { title: string; children: string }) => (
  <Page title="FaceMarq">
    <Empty icon="map-trifold" title={title} action={<Button to="/">To the start page</Button>}>
      {children}
    </Empty>
  </Page>
)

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
