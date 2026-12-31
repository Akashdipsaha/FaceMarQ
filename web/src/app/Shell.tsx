import { Fragment, type ReactNode, useEffect, useState } from 'react'
import { flushSync } from 'react-dom'
import { Link, NavLink, useLocation } from 'react-router'
import type { AlertRow } from '@/api/platform'
import { showDay, today } from '@/lib/dates'
import { Avatar, beingEdited, Dialog, Empty, Icon, IconButton, Logo, Menu, PageSign, Popover, toast } from '@/ui'
import { call, file, refresh, useApi, useSend } from './api'
import { Finder } from './Finder'
import { FocusSwitch } from './focus'
import { useFocus } from './focus-store'
import { closeLive, useLive } from './live'
import { type Area, areas, menuOf, screens } from './screens'
import { useSession } from './session'
import { UpdateButton } from './Updater'
import { outdated, startAgain } from './version'

const setTheme = (t: 'light' | 'dark' | 'auto') => {
  localStorage.setItem('fm-theme', t)
  const dark = t === 'dark' || (t === 'auto' && matchMedia('(prefers-color-scheme: dark)').matches)
  document.documentElement.dataset.theme = dark ? 'dark' : 'light'
}

export function Shell({ children }: { children: ReactNode }) {
  const me = useSession()
  const here = useLocation().pathname.slice(1)
  const focus = useFocus()
  // a form somebody is filling in stays as it is, only its figures follow
  const [drawnFor, setDrawnFor] = useState(focus)
  if (drawnFor !== focus && !beingEdited()) setDrawnFor(focus)
  const [slim, setSlim] = useState(localStorage.getItem('fm-rail') === 'slim')
  const [finding, setFinding] = useState(false)
  const [more, setMore] = useState(false)

  const current = screens.find((s) => matches(s.path, here))?.area ?? null
  // unfolded while rendering, not in an effect: the menu must open in the same frame as the page
  const [fold, setFold] = useState<{ at: Area | null; open: Area | null }>({ at: current, open: current })
  if (fold.at !== current) setFold({ at: current, open: current })
  const unfolded = fold.open
  const shown = (Object.keys(areas) as Area[]).map((a) => ({ area: a, ...areas[a], pages: menuOf(a).filter((s) => me.can(...(s.needs ?? []))) })).filter((a) => a.pages.length && (a.area !== 'me' || me.employeeId != null))
  useEffect(() => {
    setMore(false)
    // FaceMarQ was updated meanwhile: going to another page is a good moment for the new pages
    if (outdated()) void startAgain()
  }, [here])
  useEffect(() => {
    const key = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
        e.preventDefault()
        setFinding((f) => !f)
      }
    }
    addEventListener('keydown', key)
    return () => removeEventListener('keydown', key)
  }, [])

  useLive('task', (t: { title: string; state: string; message: string | null }) => {
    void refresh('tasks')
    if (t.state === 'Done') toast.ok(t.message ?? `${t.title}: done`)
    if (t.state === 'Failed') toast.error(`${t.title}: ${t.message ?? 'it did not work'}`)
    if (t.state !== 'Running') void refresh()
  })

  const signOut = useSend(() => call('POST', 'auth/sign-out'), {
    after: () => {
      closeLive()
      location.assign('/')
    },
  })

  const account = (
    <Menu
      placement="bottom-end"
      trigger={
        <button type="button" aria-label="Your account" style={{ borderRadius: 99 }}>
          <Avatar name={me.displayName} src={file(me.photoId)} size={34} />
        </button>
      }
      items={[
        { title: `${me.displayName} · ${me.role}` },
        { label: 'Light', icon: 'sun', onSelect: () => setTheme('light') },
        { label: 'Dark', icon: 'moon', onSelect: () => setTheme('dark') },
        { label: 'Same as this device', icon: 'monitor', onSelect: () => setTheme('auto') },
        { separator: true },
        { label: 'Guide', icon: 'lifebuoy', onSelect: () => window.open('/guide.html', '_blank', 'noopener') },
        { label: 'Sign out', icon: 'sign-out', onSelect: () => signOut.mutate() },
      ]}
    />
  )

  return (
    <div className="app" data-rail={slim ? 'slim' : undefined}>
      <aside className="rail">
        <Link to="/" className="rail-brand" aria-label="FaceMarQ, to the start page" style={slim ? { padding: '0 14px' } : undefined}>
          <Logo size={32} />
        </Link>
        <nav className="rail-nav" aria-label="Main">
          {shown.map((a) => {
            const open = unfolded === a.area && a.pages.length > 1 && !slim
            // the area somebody is in stays unfolded, so its pages never vanish under the pointer
            const on = current === a.area
            return (
              <div key={a.area}>
                {a.pages.length === 1 || slim ? (
                  <NavLink to={`/${a.pages[0]!.path}`} className="rail-item" aria-current={on ? 'page' : undefined} title={slim ? a.title : undefined}>
                    <Icon name={a.icon} fill={on} />
                    <span className="label">{a.title}</span>
                  </NavLink>
                ) : (
                  <button type="button" className="rail-item" data-open={on || undefined} aria-expanded={open} onClick={() => setFold({ at: current, open: open && !on ? null : a.area })}>
                    <Icon name={a.icon} fill={on} />
                    <span className="label" style={{ textAlign: 'left' }}>
                      {a.title}
                    </span>
                    <Icon name="caret-right" size={14} className="caret" style={open ? { rotate: '90deg' } : undefined} />
                  </button>
                )}
                {a.pages.length > 1 && !slim && (
                  <div className="rail-fold" data-open={open} inert={!open}>
                    <div>
                  <div className="rail-sub">
                    {a.pages.map((s) => (
                      <NavLink key={s.path} to={`/${s.path}`} end={a.pages.some((o) => o !== s && o.path.startsWith(`${s.path}/`))}>
                        {s.title}
                      </NavLink>
                    ))}
                  </div>
                    </div>
                  </div>
                )}
              </div>
            )
          })}
        </nav>
        <div className="rail-foot">
          <button
            type="button"
            className="rail-item"
            onClick={() => {
              localStorage.setItem('fm-rail', slim ? 'wide' : 'slim')
              const change = () => flushSync(() => setSlim(!slim))
              const root = document.documentElement
              root.dataset.still = '' // only the menu moves, not the page
              if (document.startViewTransition) document.startViewTransition(change).finished.finally(() => delete root.dataset.still)
              else change()
            }}
            aria-label={slim ? 'Widen the menu' : 'Narrow the menu'}
          >
            <Icon name="sidebar-simple" />
            <span className="label" style={{ textAlign: 'left' }}>
              Narrow menu
            </span>
          </button>
        </div>
      </aside>

      <div className="main" data-area={current ?? undefined}>
        <div className="topbar no-print">
          <FocusSwitch />
          <button type="button" className="search-button" aria-label="Find a page or person" onClick={() => setFinding(true)}>
            <Icon name="magnifying-glass" size={18} />
            <span>Find a page or person</span>
            <kbd className="kbd">Ctrl K</kbd>
          </button>
          <div style={{ flex: 1 }} />
          {me.isAdmin && <UpdateButton />}
          <span className="muted sm wide-only" style={{ whiteSpace: 'nowrap' }}>
            {showDay(today(), 'long')}
          </span>
          {me.can('today.view', 'terminals.view') && <Bell />}
          {account}
        </div>
        {/* drawn anew for another unit: nobody who is not shown may stay ticked */}
        <PageSign value={current && areas[current].icon}>
          <Fragment key={drawnFor}>{children}</Fragment>
        </PageSign>
      </div>

      <nav className="tabbar" aria-label="Main">
        {shown.slice(0, shown.length > 5 ? 4 : 5).map((a) => (
          <NavLink key={a.area} to={`/${a.pages[0]!.path}`} aria-current={current === a.area ? 'page' : undefined}>
            <Icon name={a.icon} size={23} fill={current === a.area} />
            {a.short ?? a.title}
          </NavLink>
        ))}
        <button type="button" onClick={() => setMore(true)}>
          <Icon name="list" size={23} />
          All
        </button>
      </nav>
      <Dialog open={more} onClose={() => setMore(false)} title="All pages">
        <div className="stack">
          {shown.map((a) => (
            <div key={a.area}>
              <div className="menu-title">{a.title}</div>
              {a.pages.map((s) => (
                <Link key={s.path} className="menu-item" to={`/${s.path}`} onClick={() => setMore(false)}>
                  <Icon name={a.icon} size={19} />
                  {s.title}
                </Link>
              ))}
            </div>
          ))}
        </div>
      </Dialog>
      {finding && <Finder onClose={() => setFinding(false)} />}
    </div>
  )
}

function matches(pattern: string, path: string) {
  const [a, b] = [pattern.split('/'), path.split('/')]
  return a.length === b.length && a.every((p, i) => p.startsWith(':') || p === b[i])
}

function Bell() {
  const { data } = useApi<AlertRow[]>('alerts', {}, { every: 120_000 })
  useLive('alert', () => void refresh('alerts'))
  const fresh = data?.some((a) => !a.seen && !a.resolvedAt)
  return (
    <Popover placement="bottom-end" onOpenChange={(open) => open && fresh && void call('POST', 'alerts/seen').then(() => void refresh('alerts'))} trigger={<IconButton icon="bell" label="Alerts" pip={fresh} />}>
      {(close) => (
        <div className="alerts">
          {!data?.length && (
            <Empty icon="check-circle" title="No alerts">
              Devices that go offline and other problems appear here.
            </Empty>
          )}
          {data?.map((a) => {
            const body = (
              <>
                <Icon name={a.resolvedAt ? 'check-circle' : a.severity === 'Info' ? 'info' : 'warning'} fill style={{ color: a.resolvedAt ? 'var(--ok)' : a.severity === 'Serious' ? 'var(--absent)' : 'var(--late)', marginTop: 1 }} />
                <span>
                  <b style={{ display: 'block' }}>{a.title}</b>
                  <span className="muted sm">
                    {a.resolvedAt ? 'Solved. ' : ''}
                    {a.text}
                  </span>
                </span>
              </>
            )
            return a.link ? (
              <Link key={a.id} to={a.link} onClick={close}>
                {body}
              </Link>
            ) : (
              <div key={a.id}>{body}</div>
            )
          })}
        </div>
      )}
    </Popover>
  )
}
